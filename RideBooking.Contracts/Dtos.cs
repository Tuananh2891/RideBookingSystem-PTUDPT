namespace RideBooking.Contracts;

public record DriverDto(
    Guid Id,
    string Name,
    string PhoneNumber,
    string VehicleNumber,
    bool IsAvailable);

public record TripDto(
    Guid Id,
    string PassengerId,
    string PassengerName,
    string PickupLocation,
    string DropoffLocation,
    TripStatus Status,
    Guid? DriverId,
    DriverDto? Driver,
    DateTimeOffset RequestedAt,
    DateTimeOffset? UpdatedAt);

public record CreateTripRequest(
    string PassengerId,
    string PassengerName,
    string PickupLocation,
    string DropoffLocation,
    DateTimeOffset? RequestedAt = null);

public record UpdateTripStatusRequest(
    TripStatus Status);
