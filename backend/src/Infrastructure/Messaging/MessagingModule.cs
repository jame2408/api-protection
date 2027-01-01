using System.Net.Security;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.Infrastructure.Messaging;

public static class MessagingModule
{
    // 漸增間隔讓短暫故障有時間復原；與首次投遞合計五次。
    private static readonly TimeSpan[] DefaultConsumerRetryIntervals =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(60),
    ];

    private const int TlsPort = 5671;

    // 套件預設只在 5671 埠加密，而且接受任何人簽發的憑證。
    private const SslPolicyErrors AnyPolicyError =
        SslPolicyErrors.RemoteCertificateNotAvailable
        | SslPolicyErrors.RemoteCertificateNameMismatch
        | SslPolicyErrors.RemoteCertificateChainErrors;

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
        services.AddSingleton<OutboxStatistics>();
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

    /// <summary>"RabbitMq:ConsumerRetryInterval" replaces the whole backoff with one fixed delay.</summary>
    public static TimeSpan[] ConsumerRetryIntervals(IConfiguration configuration) =>
        configuration.GetValue<TimeSpan?>("RabbitMq:ConsumerRetryInterval") is { } fixedInterval
            ? [.. Enumerable.Repeat(fixedInterval, OutboxRelay.MaxAttempts - 1)]
            : [.. DefaultConsumerRetryIntervals];

    /// <summary>Broker address plus the retry policy every receive endpoint shares.</summary>
    public static void UseDomainEventTransport(
        this IRabbitMqBusFactoryConfigurator cfg, IConfiguration configuration)
    {
        var host = configuration["RabbitMq:Host"]
            ?? throw new InvalidOperationException("RabbitMq:Host is required (amqp URI).");

        var address = new Uri(host);
        cfg.Host(address, broker =>
        {
            if (address.Scheme is "amqps" or "rabbitmqs" || address.Port == TlsPort)
                broker.UseSsl(ssl => ssl.EnforcePolicyErrors(AnyPolicyError));
        });
        // ADR-032 Implementation Rule 4: five attempts in total, then the error queue.
        cfg.UseMessageRetry(retry => retry.Intervals(ConsumerRetryIntervals(configuration)));
    }
}
