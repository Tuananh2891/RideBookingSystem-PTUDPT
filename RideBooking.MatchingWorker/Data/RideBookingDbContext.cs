using Microsoft.EntityFrameworkCore;

namespace RideBooking.MatchingWorker.Data;

public class RideBookingDbContext(DbContextOptions<RideBookingDbContext> options) : DbContext(options)
{
    public DbSet<Trip> Trips => Set<Trip>();
    public DbSet<Driver> Drivers => Set<Driver>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Driver>(entity =>
        {
            entity.ToTable("drivers");
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Name).HasMaxLength(150).IsRequired();
            entity.Property(d => d.PhoneNumber).HasMaxLength(30).IsRequired();
            entity.Property(d => d.VehicleNumber).HasMaxLength(30).IsRequired();
            entity.Property(d => d.IsAvailable).IsRequired();
            entity.HasIndex(d => d.IsAvailable);
        });

        modelBuilder.Entity<Trip>(entity =>
        {
            entity.ToTable("trips");
            entity.HasKey(t => t.Id);
            entity.Property(t => t.PassengerId).HasMaxLength(100).IsRequired();
            entity.Property(t => t.PassengerName).HasMaxLength(150).IsRequired();
            entity.Property(t => t.PickupLocation).HasMaxLength(300).IsRequired();
            entity.Property(t => t.DropoffLocation).HasMaxLength(300).IsRequired();
            entity.Property(t => t.Status).HasConversion<string>().HasMaxLength(30).IsRequired();
            entity.Property(t => t.RequestedAt).IsRequired();
            entity.Property(t => t.UpdatedAt);

            entity.HasIndex(t => t.PassengerId);
            entity.HasIndex(t => t.Status);

            entity.HasOne(t => t.Driver)
                .WithMany(d => d.Trips)
                .HasForeignKey(t => t.DriverId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
