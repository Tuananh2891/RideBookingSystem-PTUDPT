using RideBooking.Contracts;

namespace RideBooking.TripApi.Data;

public class Driver
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string VehicleNumber { get; set; } = string.Empty;
    public bool IsAvailable { get; set; } = true;

    public ICollection<Trip> Trips { get; set; } = new List<Trip>();

    public DriverDto ToDto() => new(
        Id,
        Name,
        PhoneNumber,
        VehicleNumber,
        IsAvailable);
}

public class Trip
{
    public Guid Id { get; set; }
    public string PassengerId { get; set; } = string.Empty;
    public string PassengerName { get; set; } = string.Empty;
    public string PickupLocation { get; set; } = string.Empty;
    public string DropoffLocation { get; set; } = string.Empty;
    public TripStatus Status { get; set; } = TripStatus.Requested;
    public Guid? DriverId { get; set; }
    public Driver? Driver { get; set; }
    public DateTimeOffset RequestedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }

    public TripDto ToDto() => new(
        Id,
        PassengerId,
        PassengerName,
        PickupLocation,
        DropoffLocation,
        Status,
        DriverId,
        Driver?.ToDto(),
        RequestedAt,
        UpdatedAt);
}
