using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace ApiKeyManagement.Infrastructure.Telemetry;

internal static class TelemetryModule
{
    public static IServiceCollection AddValidationTelemetry(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<TelemetryOptions>().Bind(configuration.GetSection(TelemetryOptions.SectionName));

        // 第一次使用才連線；Redis 停擺不得擋下啟動或金鑰驗證。
        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            var options = ConfigurationOptions.Parse(configuration["Redis:ConnectionString"]
                ?? throw new InvalidOperationException("Redis:ConnectionString is required."));
            options.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(options);
        });

        services.AddSingleton<ValidationTelemetryChannel>();
        services.AddSingleton<IValidationTelemetry>(sp => sp.GetRequiredService<ValidationTelemetryChannel>());
        services.AddSingleton<RedisUsageMetricsStore>();
        services.AddSingleton<IUsageMetricsStore>(sp => sp.GetRequiredService<RedisUsageMetricsStore>());
        services.AddScoped<ValidationTelemetryWriter>();

        return services;
    }
}

/// <summary>Configuration section "Telemetry".</summary>
public sealed class TelemetryOptions
{
    public const string SectionName = "Telemetry";

    public int ChannelCapacity { get; set; } = 100_000;
    public TimeSpan Retention { get; set; } = TimeSpan.FromHours(24);

    /// <summary>Memory bound; a key busier than this loses its oldest attempts first.</summary>
    public int MaxAttemptsPerKey { get; set; } = 500_000;
}
