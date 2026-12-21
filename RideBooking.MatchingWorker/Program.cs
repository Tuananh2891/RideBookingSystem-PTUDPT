using Microsoft.EntityFrameworkCore;
using RideBooking.Contracts;
using RideBooking.MatchingWorker;
using RideBooking.MatchingWorker.Data;

var builder = Host.CreateApplicationBuilder(args);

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

builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
