using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RideBooking.Contracts;
using RideBooking.MatchingWorker.Data;

namespace RideBooking.MatchingWorker;

public class Worker(
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqOptions> rabbitOptions,
    ILogger<Worker> logger) : BackgroundService
{
    private readonly RabbitMqOptions _options = rabbitOptions.Value;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("RideBooking.MatchingWorker starting...");

        await WaitForDatabaseAsync(stoppingToken);

        int attempt = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            attempt++;
            IConnection? connection = null;
            IChannel? channel = null;

            try
            {
                var factory = new ConnectionFactory
                {
                    HostName = _options.HostName,
                    Port = _options.Port,
                    UserName = _options.UserName,
                    Password = _options.Password,
                    VirtualHost = _options.VirtualHost,
                    AutomaticRecoveryEnabled = true,
                    NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
                };

                logger.LogInformation(
                    "Connecting to RabbitMQ at {Host}:{Port} (attempt {Attempt})...",
                    _options.HostName, _options.Port, attempt);

                connection = await factory.CreateConnectionAsync("RideBooking.MatchingWorker", stoppingToken);
                channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

                await DeclareTopologyAsync(channel, stoppingToken);
                await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken: stoppingToken);

                attempt = 0;
                var shutdownTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                connection.ConnectionShutdownAsync += (_, args) =>
                {
                    logger.LogWarning("RabbitMQ connection shutdown detected: {ReplyText}", args.ReplyText);
                    shutdownTcs.TrySetResult();
                    return Task.CompletedTask;
                };

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, ea) =>
                {
                    await HandleMessageAsync(channel, ea, stoppingToken);
                };

                await channel.BasicConsumeAsync(
                    queue: _options.TripRequestedQueue,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                logger.LogInformation(
                    "MatchingWorker is listening on queue '{Queue}' for TripRequestedEvent messages.",
                    _options.TripRequestedQueue);

                using var reg = stoppingToken.Register(() => shutdownTcs.TrySetResult());
                await shutdownTcs.Task;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                var delay = TimeSpan.FromSeconds(Math.Min(15, Math.Max(3, attempt * 2)));
                logger.LogWarning(ex,
                    "RabbitMQ connection/consumer error in MatchingWorker. Retrying in {DelaySeconds}s...",
                    delay.TotalSeconds);

                try
                {
                    await Task.Delay(delay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
            finally
            {
                if (channel is not null)
                {
                    await channel.DisposeAsync();
                }

                if (connection is not null)
                {
                    await connection.DisposeAsync();
                }
            }
        }

        logger.LogInformation("RideBooking.MatchingWorker stopped.");
    }

    private async Task WaitForDatabaseAsync(CancellationToken stoppingToken)
    {
        int attempt = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            attempt++;
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<RideBookingDbContext>();
                await db.Database.EnsureCreatedAsync(stoppingToken);
                var driverCount = await db.Drivers.CountAsync(stoppingToken);
                logger.LogInformation("PostgreSQL connection verified by MatchingWorker. Total drivers in DB: {Count}.", driverCount);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                var delay = TimeSpan.FromSeconds(Math.Min(10, attempt * 2));
                logger.LogWarning(ex,
                    "PostgreSQL is not reachable yet (attempt {Attempt}). Retrying in {DelaySeconds}s...",
                    attempt, delay.TotalSeconds);
                await Task.Delay(delay, stoppingToken);
            }
        }
    }

    private async Task HandleMessageAsync(IChannel channel, BasicDeliverEventArgs ea, CancellationToken stoppingToken)
    {
        var json = Encoding.UTF8.GetString(ea.Body.ToArray());
        TripRequestedEvent? evt;

        try
        {
            evt = JsonSerializer.Deserialize<TripRequestedEvent>(json, _jsonOptions);
            if (evt is null)
            {
                logger.LogError("Received null TripRequestedEvent payload. Rejecting message without requeue.");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
                return;
            }
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Invalid JSON in TripRequestedEvent queue: {Payload}. Rejecting without requeue.", json);
            await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            return;
        }

        logger.LogInformation(
            "Received TripRequestedEvent for Trip {TripId} (Passenger: '{PassengerId}', '{Pickup}' -> '{Dropoff}').",
            evt.TripId, evt.PassengerId, evt.PickupLocation, evt.DropoffLocation);

        try
        {
            var matched = await TryMatchDriverAsync(channel, evt, stoppingToken);
            if (matched)
            {
                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: stoppingToken);
            }
            else
            {
                // Chưa có tài xế rảnh -> chờ 5s rồi đưa lại vào queue để thử lại khi có tài xế hoàn thành chuyến
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: true, cancellationToken: stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Cho phép message quay lại queue khi worker đang tắt
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "Transient error while matching driver for Trip {TripId}. Requeueing after 3s...",
                evt.TripId);
            await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: true, cancellationToken: stoppingToken);
        }
    }

    /// <summary>
    /// Thực hiện tìm tài xế khả dụng, gán vào chuyến xe và publish TripStatusChangedEvent.
    /// Trả về true nếu xử lý hoàn tất (đã gán tài xế hoặc chuyến không còn ở trạng thái Requested),
    /// trả về false nếu tạm thời chưa có tài xế khả dụng và cần thử lại sau.
    /// </summary>
    private async Task<bool> TryMatchDriverAsync(IChannel channel, TripRequestedEvent evt, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RideBookingDbContext>();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var trip = await db.Trips.FirstOrDefaultAsync(t => t.Id == evt.TripId, ct);
        if (trip is null)
        {
            logger.LogWarning("Trip {TripId} not found in database. Skipping matching.", evt.TripId);
            await transaction.CommitAsync(ct);
            return true;
        }

        if (trip.Status == TripStatus.Cancelled)
        {
            logger.LogInformation(
                "Trip {TripId} has already been Cancelled. Keeping status Cancelled and skipping driver assignment.",
                trip.Id);
            await transaction.CommitAsync(ct);
            return true;
        }

        if (trip.Status != TripStatus.Requested)
        {
            logger.LogInformation(
                "Trip {TripId} is already in status {Status}. Skipping duplicate matching.",
                trip.Id, trip.Status);
            await transaction.CommitAsync(ct);
            return true;
        }

        var driver = await db.Drivers
            .Where(d => d.IsAvailable)
            .OrderBy(d => d.Name)
            .FirstOrDefaultAsync(ct);

        if (driver is null)
        {
            logger.LogWarning(
                "No available driver found for Trip {TripId} right now. Will retry in 5 seconds.",
                trip.Id);
            await transaction.RollbackAsync(ct);
            return false;
        }

        var oldStatus = trip.Status;
        driver.IsAvailable = false;
        trip.DriverId = driver.Id;
        trip.Status = TripStatus.Matched;
        trip.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        logger.LogInformation(
            "Assigned Driver {DriverId} ('{DriverName}', Vehicle: {Vehicle}) to Trip {TripId}. Status changed {OldStatus} -> {NewStatus}.",
            driver.Id, driver.Name, driver.VehicleNumber, trip.Id, oldStatus, trip.Status);

        var statusChangedEvent = new TripStatusChangedEvent(
            trip.Id,
            trip.PassengerId,
            trip.PassengerName,
            trip.PickupLocation,
            trip.DropoffLocation,
            oldStatus,
            trip.Status,
            driver.Id,
            driver.Name,
            driver.PhoneNumber,
            driver.VehicleNumber,
            trip.UpdatedAt.Value,
            $"Đã tìm thấy tài xế {driver.Name} (Xe: {driver.VehicleNumber}, SĐT: {driver.PhoneNumber}) cho chuyến xe của bạn!");

        await PublishStatusChangedAsync(channel, statusChangedEvent, ct);
        return true;
    }

    private async Task PublishStatusChangedAsync(IChannel channel, TripStatusChangedEvent evt, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(evt, _jsonOptions);
        var body = Encoding.UTF8.GetBytes(payload);

        var props = new BasicProperties
        {
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            MessageId = Guid.NewGuid().ToString(),
            Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            Type = nameof(TripStatusChangedEvent)
        };

        await channel.BasicPublishAsync(
            exchange: _options.ExchangeName,
            routingKey: MessagingConstants.TripStatusChangedRoutingKey,
            mandatory: false,
            basicProperties: props,
            body: body,
            cancellationToken: ct);

        logger.LogInformation(
            "Published TripStatusChangedEvent for Trip {TripId} ({OldStatus} -> {NewStatus}) to exchange '{Exchange}'.",
            evt.TripId, evt.OldStatus, evt.NewStatus, _options.ExchangeName);
    }

    private async Task DeclareTopologyAsync(IChannel channel, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(
            exchange: _options.ExchangeName,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            cancellationToken: ct);

        await channel.QueueDeclareAsync(
            queue: _options.TripRequestedQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: ct);

        await channel.QueueBindAsync(
            queue: _options.TripRequestedQueue,
            exchange: _options.ExchangeName,
            routingKey: MessagingConstants.TripRequestedRoutingKey,
            cancellationToken: ct);

        await channel.QueueDeclareAsync(
            queue: _options.TripStatusChangedQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: ct);

        await channel.QueueBindAsync(
            queue: _options.TripStatusChangedQueue,
            exchange: _options.ExchangeName,
            routingKey: MessagingConstants.TripStatusChangedRoutingKey,
            cancellationToken: ct);
    }
}
