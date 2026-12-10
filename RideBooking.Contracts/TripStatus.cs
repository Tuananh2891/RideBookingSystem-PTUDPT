using System.Text.Json.Serialization;

namespace RideBooking.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TripStatus
{
    Requested = 0,
    Matched = 1,
    InProgress = 2,
    Completed = 3,
    Cancelled = 4
}
