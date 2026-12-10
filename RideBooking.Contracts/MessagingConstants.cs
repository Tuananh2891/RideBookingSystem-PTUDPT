namespace RideBooking.Contracts;

public static class MessagingConstants
{
    public const string DefaultExchangeName = "ridebooking.events";

    public const string TripRequestedRoutingKey = "trip.requested";
    public const string TripStatusChangedRoutingKey = "trip.status-changed";

    public const string DefaultTripRequestedQueue = "ridebooking.trip.requested";
    public const string DefaultTripStatusChangedQueue = "ridebooking.trip.status-changed";

    public const string TripsHubPath = "/hubs/trips";
    public const string TripStatusChangedHubMethod = "TripStatusChanged";
}
