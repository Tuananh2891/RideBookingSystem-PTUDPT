namespace RideBooking.Contracts;

public record TripRequestedEvent(
    Guid TripId,
    string PassengerId,
    string PassengerName,
    string PickupLocation,
    string DropoffLocation,
    DateTimeOffset RequestedAt);

public record TripStatusChangedEvent(
    Guid TripId,
    string PassengerId,
    string PassengerName,
    string PickupLocation,
    string DropoffLocation,
    TripStatus OldStatus,
    TripStatus NewStatus,
    Guid? DriverId,
    string? DriverName,
    string? DriverPhone,
    string? VehicleNumber,
    DateTimeOffset ChangedAt,
    string Message);
