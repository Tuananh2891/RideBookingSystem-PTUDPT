namespace RideBooking.Contracts;

public class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string HostName { get; set; } = string.Empty;
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string VirtualHost { get; set; } = "/";
    public string ExchangeName { get; set; } = MessagingConstants.DefaultExchangeName;
    public string TripRequestedQueue { get; set; } = MessagingConstants.DefaultTripRequestedQueue;
    public string TripStatusChangedQueue { get; set; } = MessagingConstants.DefaultTripStatusChangedQueue;
}
