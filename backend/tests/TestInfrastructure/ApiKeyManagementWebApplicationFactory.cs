using ApiKeyManagement.KeyLifecycle.LockKey;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ApiKeyManagement.TestInfrastructure;

/// <summary>
/// Custom WebApplicationFactory that wires the Host to test containers.
/// Consumed by all BC test projects via Reqnroll [BeforeTestRun] hooks.
/// </summary>
public class ApiKeyManagementWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _postgresConnectionString;
    private readonly string _rabbitMqConnectionString;

    private readonly string? _redisConnectionString;

    public ApiKeyManagementWebApplicationFactory(
        string postgresConnectionString,
        string rabbitMqConnectionString,
        string? redisConnectionString = null)
    {
        _postgresConnectionString = postgresConnectionString;
        _rabbitMqConnectionString = rabbitMqConnectionString;
        _redisConnectionString = redisConnectionString;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Set env vars before the host reads configuration.
        // ASP.NET Core env vars (format: Key__NestedKey) override all appsettings files.
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", _postgresConnectionString);
        Environment.SetEnvironmentVariable("RabbitMq__Host", _rabbitMqConnectionString);
        if (_redisConnectionString is not null)
            Environment.SetEnvironmentVariable("Redis__ConnectionString", _redisConnectionString);
        // Documentation address ranges (RFC 5737) standing in for two cities.
        SetGeoNetwork(0, "203.0.113.0/24", "Taipei", "TW", "25.033", "121.565");
        SetGeoNetwork(1, "198.51.100.0/24", "New York", "US", "40.713", "-74.006");
        // Retry backoff without the waiting.
        Environment.SetEnvironmentVariable("Detection__LockRetryBaseDelay", "00:00:00");
        // ADR-032 §5: no background services; steps call the relay / handlers directly.
        Environment.SetEnvironmentVariable("BackgroundJobs__Enabled", "false");
        // ADR-032: consumer retries finish quickly in tests (dead-letter path included).
        Environment.SetEnvironmentVariable("RabbitMq__ConsumerRetryInterval", "00:00:00.050");
        // ADR-017: fake pepper for functional tests (not a secret — same pattern as connection strings above).
        Environment.SetEnvironmentVariable(
            "ApiKeyHashing__Pepper",
            Convert.ToBase64String("functional-test-pepper-32bytes!!"u8));
        // ADR-024 §5: test JWT signing key — same constant TestTokenFactory signs tokens with.
        Environment.SetEnvironmentVariable("Jwt__SigningKey", TestTokenFactory.SigningKeyBase64);

        builder.ConfigureServices(services =>
        {
            // Freeze TimeProvider so expiry-boundary scenarios share one deterministic
            // "now" between the test's When step and the handler's guard (see FrozenTimeProvider).
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(new FrozenTimeProvider());

            services.RemoveAll<INotificationSender>();
            services.AddSingleton<INotificationSender, RecordingNotificationSender>();

            services.RemoveAll<IKeyLockService>();
            services.AddSingleton<KeyLockFaults>();
            services.AddScoped<KeyLockService>();
            services.AddScoped<IKeyLockService, FaultInjectingKeyLockService>();
        });
    }

    private static void SetGeoNetwork(
        int index, string cidr, string city, string country, string latitude, string longitude)
    {
        var prefix = $"GeoIp__Networks__{index}__";
        Environment.SetEnvironmentVariable(prefix + "Cidr", cidr);
        Environment.SetEnvironmentVariable(prefix + "City", city);
        Environment.SetEnvironmentVariable(prefix + "Country", country);
        Environment.SetEnvironmentVariable(prefix + "Latitude", latitude);
        Environment.SetEnvironmentVariable(prefix + "Longitude", longitude);
    }
}
