using Microsoft.EntityFrameworkCore;

namespace RideBooking.TripApi.Data;

public static class DbInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, ILogger logger, CancellationToken cancellationToken = default)
    {
        const int maxRetries = 10;

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                using var scope = services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<RideBookingDbContext>();

                logger.LogInformation("Ensuring PostgreSQL database schema exists (attempt {Attempt}/{MaxRetries})...", attempt, maxRetries);
                await db.Database.EnsureCreatedAsync(cancellationToken);

                if (!await db.Drivers.AnyAsync(cancellationToken))
                {
                    var seedDrivers = new List<Driver>
                    {
                        new()
                        {
                            Id = Guid.Parse("11111111-1111-1111-1111-111111111101"),
                            Name = "Nguyễn Văn An",
                            PhoneNumber = "0901234501",
                            VehicleNumber = "59A-123.45",
                            IsAvailable = true
                        },
                        new()
                        {
                            Id = Guid.Parse("11111111-1111-1111-1111-111111111102"),
                            Name = "Trần Minh Tuấn",
                            PhoneNumber = "0901234502",
                            VehicleNumber = "59A-678.90",
                            IsAvailable = true
                        },
                        new()
                        {
                            Id = Guid.Parse("11111111-1111-1111-1111-111111111103"),
                            Name = "Lê Hoàng Nam",
                            PhoneNumber = "0901234503",
                            VehicleNumber = "51G-246.80",
                            IsAvailable = true
                        },
                        new()
                        {
                            Id = Guid.Parse("11111111-1111-1111-1111-111111111104"),
                            Name = "Phạm Quốc Bảo",
                            PhoneNumber = "0901234504",
                            VehicleNumber = "51H-135.79",
                            IsAvailable = true
                        },
                        new()
                        {
                            Id = Guid.Parse("11111111-1111-1111-1111-111111111105"),
                            Name = "Võ Thanh Hải",
                            PhoneNumber = "0901234505",
                            VehicleNumber = "59X3-998.88",
                            IsAvailable = true
                        }
                    };

                    db.Drivers.AddRange(seedDrivers);
                    await db.SaveChangesAsync(cancellationToken);
                    logger.LogInformation("Seeded {Count} initial available drivers into PostgreSQL.", seedDrivers.Count);
                }
                else
                {
                    var availableCount = await db.Drivers.CountAsync(d => d.IsAvailable, cancellationToken);
                    logger.LogInformation("Database ready. Current available drivers: {AvailableCount}.", availableCount);
                }

                return;
            }
            catch (Exception ex) when (attempt < maxRetries && !cancellationToken.IsCancellationRequested)
            {
                var delay = TimeSpan.FromSeconds(Math.Min(5, attempt * 2));
                logger.LogWarning(ex, "PostgreSQL not ready yet (attempt {Attempt}/{MaxRetries}). Retrying in {DelaySeconds}s...",
                    attempt, maxRetries, delay.TotalSeconds);
                await Task.Delay(delay, cancellationToken);
            }
        }
    }
}
