using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.LockKey;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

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
        // ASP.NET Core env vars (format: Key:NestedKey) override all appsettings files.
        builder.UseSetting("ConnectionStrings:Default", _postgresConnectionString);
        builder.UseSetting("RabbitMq:Host", _rabbitMqConnectionString);
        if (_redisConnectionString is not null)
            builder.UseSetting("Redis:ConnectionString", _redisConnectionString);
        // 既有場景的設定檔 scope 維持 bearer 即可用；需要簽章的情境自行開啟（ADR-037 §2）。
        builder.UseSetting("ScopeRegistry:RequireSignatureByDefault", "false");
        // Documentation address ranges (RFC 5737) standing in for two cities.
        SetGeoNetwork(builder, 0, "203.0.113.0/24", "Taipei", "TW", "25.033", "121.565");
        SetGeoNetwork(builder, 1, "198.51.100.0/24", "New York", "US", "40.713", "-74.006");
        // 場景與測試共用同一個 sub，整輪下來必然超過每分鐘額度；限速的測試自己開啟。
        builder.UseSetting("ManagementRateLimit:Enabled", "false");
        // Retry backoff without the waiting.
        builder.UseSetting("Detection:LockRetryBaseDelay", "00:00:00");
        // ADR-032 §5: no background services; steps call the relay / handlers directly.
        builder.UseSetting("BackgroundJobs:Enabled", "false");
        // ADR-032: consumer retries finish quickly in tests (dead-letter path included).
        builder.UseSetting("RabbitMq:ConsumerRetryInterval", "00:00:00.050");
        // ADR-017: fake pepper for functional tests (not a secret — same pattern as connection strings above).
        builder.UseSetting(
            "ApiKeyHashing:Pepper",
            Convert.ToBase64String("functional-test-pepper-32bytes!!"u8));
        // ADR-024 §5: test JWT signing key — same constant TestTokenFactory signs tokens with.
        builder.UseSetting("Jwt:SigningKey", TestTokenFactory.SigningKeyBase64);

        // 測試 host 啟動時資料表還沒建，且場景自己決定 registry 內容：清掉開發用的範例 scope。
        builder.ConfigureServices((context, services) =>
        {
            if (context.HostingEnvironment.IsDevelopment())
                services.PostConfigure<ScopeRegistryOptions>(options => options.Scopes = []);
        });

        builder.ConfigureServices(services =>
        {
            // Freeze TimeProvider so expiry-boundary scenarios share one deterministic
            // "now" between the test's When step and the handler's guard (see FrozenTimeProvider).
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(new FrozenTimeProvider());

            services.RemoveAll<INotificationSender>();
            services.AddSingleton<INotificationSender, RecordingNotificationSender>();

            services.RemoveAll<IKeyLockService>();
            services.AddSingleton<IStartupFilter, OpenApiContract.StartupFilter>();

            services.AddSingleton<KeyLockFaults>();
            services.AddScoped<KeyLockService>();
            services.AddScoped<IKeyLockService, FaultInjectingKeyLockService>();
        });
    }

    private static void SetGeoNetwork(
        IWebHostBuilder builder, int index, string cidr, string city, string country, string latitude, string longitude)
    {
        var prefix = $"GeoIp:Networks:{index}:";
        builder.UseSetting(prefix + "Cidr", cidr);
        builder.UseSetting(prefix + "City", city);
        builder.UseSetting(prefix + "Country", country);
        builder.UseSetting(prefix + "Latitude", latitude);
        builder.UseSetting(prefix + "Longitude", longitude);
    }
}
