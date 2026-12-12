using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using RideBooking.Contracts;
using RideBooking.TripApi.Data;
using RideBooking.TripApi.Messaging;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddOpenApi();

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Missing configuration 'ConnectionStrings:DefaultConnection'. Please configure it in appsettings.json or environment variables.");
}

var rabbitHost = builder.Configuration[$"{RabbitMqOptions.SectionName}:HostName"];
if (string.IsNullOrWhiteSpace(rabbitHost))
{
    throw new InvalidOperationException(
        "Missing configuration 'RabbitMq:HostName'. Please configure RabbitMQ settings in appsettings.json or environment variables.");
}

builder.Services.AddDbContext<RideBookingDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.Configure<RabbitMqOptions>(
    builder.Configuration.GetSection(RabbitMqOptions.SectionName));

builder.Services.AddSingleton<IRabbitMqPublisher, RabbitMqPublisher>();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.SetIsOriginAllowed(_ => true)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

var app = builder.Build();

app.UseCors();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

await DbInitializer.InitializeAsync(app.Services, app.Logger);

app.MapGet("/", () => Results.Ok(new
{
    Service = "RideBooking.TripApi",
    Status = "Running",
    Timestamp = DateTimeOffset.UtcNow
}));

// 1. POST /trips - Tạo chuyến xe mới (trạng thái Requested) và publish TripRequestedEvent
app.MapPost("/trips", async (
    CreateTripRequest request,
    RideBookingDbContext db,
    IRabbitMqPublisher publisher,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.PassengerId))
    {
        return Results.BadRequest(new { Error = "PassengerId is required." });
    }

    if (string.IsNullOrWhiteSpace(request.PickupLocation) || string.IsNullOrWhiteSpace(request.DropoffLocation))
    {
        return Results.BadRequest(new { Error = "PickupLocation and DropoffLocation are required." });
    }

    var passengerName = string.IsNullOrWhiteSpace(request.PassengerName)
        ? request.PassengerId.Trim()
        : request.PassengerName.Trim();

    var trip = new Trip
    {
        Id = Guid.NewGuid(),
        PassengerId = request.PassengerId.Trim(),
        PassengerName = passengerName,
        PickupLocation = request.PickupLocation.Trim(),
        DropoffLocation = request.DropoffLocation.Trim(),
        Status = TripStatus.Requested,
        RequestedAt = (request.RequestedAt ?? DateTimeOffset.UtcNow).ToUniversalTime()
    };

    db.Trips.Add(trip);
    await db.SaveChangesAsync(ct);

    logger.LogInformation(
        "Created Trip {TripId} for Passenger '{PassengerId}' ({PassengerName}) from '{Pickup}' to '{Dropoff}' with status {Status}.",
        trip.Id, trip.PassengerId, trip.PassengerName, trip.PickupLocation, trip.DropoffLocation, trip.Status);

    var requestedEvent = new TripRequestedEvent(
        trip.Id,
        trip.PassengerId,
        trip.PassengerName,
        trip.PickupLocation,
        trip.DropoffLocation,
        trip.RequestedAt);

    await publisher.PublishAsync(MessagingConstants.TripRequestedRoutingKey, requestedEvent, ct);

    return Results.Created($"/trips/{trip.Id}", trip.ToDto());
})
.WithName("CreateTrip");

// 2. GET /trips/{id} - Tra cứu chi tiết chuyến xe
app.MapGet("/trips/{id:guid}", async (
    Guid id,
    RideBookingDbContext db,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    logger.LogInformation("Fetching details for Trip {TripId}.", id);

    var trip = await db.Trips
        .AsNoTracking()
        .Include(t => t.Driver)
        .FirstOrDefaultAsync(t => t.Id == id, ct);

    if (trip is null)
    {
        logger.LogWarning("Trip {TripId} was not found.", id);
        return Results.NotFound(new { Error = $"Trip '{id}' not found." });
    }

    return Results.Ok(trip.ToDto());
})
.WithName("GetTripById");

// 3. GET /users/{userId}/trips - Tra cứu lịch sử chuyến xe của hành khách
app.MapGet("/users/{userId}/trips", async (
    string userId,
    RideBookingDbContext db,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    logger.LogInformation("Fetching trip history for Passenger '{PassengerId}'.", userId);

    var trips = await db.Trips
        .AsNoTracking()
        .Include(t => t.Driver)
        .Where(t => t.PassengerId == userId)
        .OrderByDescending(t => t.RequestedAt)
        .ToListAsync(ct);

    var result = trips.Select(t => t.ToDto()).ToList();
    logger.LogInformation("Found {Count} trip(s) for Passenger '{PassengerId}'.", result.Count, userId);

    return Results.Ok(result);
})
.WithName("GetUserTrips");

// 4. PATCH /trips/{id}/status - Cập nhật trạng thái chuyến xe và publish TripStatusChangedEvent
app.MapPatch("/trips/{id:guid}/status", async (
    Guid id,
    UpdateTripStatusRequest request,
    RideBookingDbContext db,
    IRabbitMqPublisher publisher,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    if (!Enum.IsDefined(request.Status))
    {
        return Results.BadRequest(new { Error = "Invalid TripStatus value." });
    }

    var trip = await db.Trips
        .Include(t => t.Driver)
        .FirstOrDefaultAsync(t => t.Id == id, ct);

    if (trip is null)
    {
        logger.LogWarning("Cannot update status: Trip {TripId} was not found.", id);
        return Results.NotFound(new { Error = $"Trip '{id}' not found." });
    }

    var oldStatus = trip.Status;
    trip.Status = request.Status;
    trip.UpdatedAt = DateTimeOffset.UtcNow;

    // Giải phóng tài xế trở lại trạng thái khả dụng khi chuyến xe hoàn thành hoặc bị hủy
    if (request.Status is TripStatus.Completed or TripStatus.Cancelled && trip.Driver is not null)
    {
        trip.Driver.IsAvailable = true;
        logger.LogInformation(
            "Driver {DriverId} ({DriverName}) released back to available because Trip {TripId} became {Status}.",
            trip.Driver.Id, trip.Driver.Name, trip.Id, trip.Status);
    }

    await db.SaveChangesAsync(ct);

    logger.LogInformation(
        "Updated Trip {TripId} status from {OldStatus} to {NewStatus}.",
        trip.Id, oldStatus, trip.Status);

    var statusMessage = trip.Status switch
    {
        TripStatus.Requested => "Chuyến xe đang chờ tìm tài xế.",
        TripStatus.Matched => $"Tài xế {trip.Driver?.Name ?? "được phân công"} đã nhận chuyến.",
        TripStatus.InProgress => "Chuyến xe đang trong hành trình.",
        TripStatus.Completed => "Chuyến xe đã hoàn thành. Cảm ơn quý khách!",
        TripStatus.Cancelled => "Chuyến xe đã bị hủy.",
        _ => $"Trạng thái chuyến xe cập nhật thành {trip.Status}."
    };

    var statusChangedEvent = new TripStatusChangedEvent(
        trip.Id,
        trip.PassengerId,
        trip.PassengerName,
        trip.PickupLocation,
        trip.DropoffLocation,
        oldStatus,
        trip.Status,
        trip.DriverId,
        trip.Driver?.Name,
        trip.Driver?.PhoneNumber,
        trip.Driver?.VehicleNumber,
        trip.UpdatedAt.Value,
        statusMessage);

    await publisher.PublishAsync(MessagingConstants.TripStatusChangedRoutingKey, statusChangedEvent, ct);

    return Results.Ok(trip.ToDto());
})
.WithName("UpdateTripStatus");

// 5. GET /drivers/available - Lấy danh sách tài xế đang khả dụng
app.MapGet("/drivers/available", async (
    RideBookingDbContext db,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    var drivers = await db.Drivers
        .AsNoTracking()
        .Where(d => d.IsAvailable)
        .OrderBy(d => d.Name)
        .ToListAsync(ct);

    var result = drivers.Select(d => d.ToDto()).ToList();
    logger.LogInformation("Fetched {Count} available driver(s).", result.Count);

    return Results.Ok(result);
})
.WithName("GetAvailableDrivers");

app.Run();
