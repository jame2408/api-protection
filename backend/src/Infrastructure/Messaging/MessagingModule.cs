using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.Infrastructure.Messaging;

public static class MessagingModule
{
    private static readonly TimeSpan DefaultConsumerRetryInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// ADR-032: MassTransit over RabbitMQ. Each BC adds its consumers through a
    /// <paramref name="consumerRegistrations"/> entry; endpoint (queue) names are the kebab-cased
    /// consumer class name without the "Consumer" suffix, dead letters go to "{name}_error".
    /// </summary>
    public static IServiceCollection AddMessaging(
        this IServiceCollection services,
        IConfiguration configuration,
        params Action<IBusRegistrationConfigurator>[] consumerRegistrations)
    {
        services.AddScoped<OutboxRelay>();
        services.AddMassTransit(bus =>
        {
            bus.DisableUsageTelemetry();
            bus.SetKebabCaseEndpointNameFormatter();
            foreach (var register in consumerRegistrations)
                register(bus);

            bus.UsingRabbitMq((context, cfg) =>
            {
                cfg.UseDomainEventTransport(configuration);
                cfg.ConfigureEndpoints(context);
            });
        });

        return services;
    }

    /// <summary>Broker address plus the retry policy every receive endpoint shares.</summary>
    public static void UseDomainEventTransport(
        this IRabbitMqBusFactoryConfigurator cfg, IConfiguration configuration)
    {
        var host = configuration["RabbitMq:Host"]
            ?? throw new InvalidOperationException("RabbitMq:Host is required (amqp URI).");
        var retryInterval = configuration.GetValue<TimeSpan?>("RabbitMq:ConsumerRetryInterval")
            ?? DefaultConsumerRetryInterval;

        cfg.Host(new Uri(host));
        // ADR-032 Implementation Rule 4: five attempts in total, then the error queue.
        cfg.UseMessageRetry(retry => retry.Interval(OutboxRelay.MaxAttempts - 1, retryInterval));
    }
}
