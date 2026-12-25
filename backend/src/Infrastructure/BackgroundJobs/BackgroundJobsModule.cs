using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Configuration section "BackgroundJobs".</summary>
public sealed class BackgroundJobOptions
{
    public const string SectionName = "BackgroundJobs";

    public bool Enabled { get; set; } = true;
    public TimeSpan OutboxRelayInterval { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan KeyLifecycleInterval { get; set; } = TimeSpan.FromMinutes(1);
    public TimeSpan KeyNoticeInterval { get; set; } = TimeSpan.FromHours(1);
    public TimeSpan AuditExportInterval { get; set; } = TimeSpan.FromSeconds(10);
    public TimeSpan TelemetryFlushInterval { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan SecurityEventFlushInterval { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan DetectionInterval { get; set; } = TimeSpan.FromSeconds(10);
    public TimeSpan SecurityAlertInterval { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan BaselineCalculationInterval { get; set; } = TimeSpan.FromHours(1);
    public TimeSpan RetentionInterval { get; set; } = TimeSpan.FromDays(1);
    public TimeSpan SignatureNonceCleanupInterval { get; set; } = TimeSpan.FromMinutes(1);
    public TimeSpan DeadLetterRetryInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How soon the dead letter retry looks again while the broker is unreachable.</summary>
    public TimeSpan DeadLetterBusNotReadyDelay { get; set; } = TimeSpan.FromMinutes(1);
}

public static class BackgroundJobsModule
{
    public static IServiceCollection AddBackgroundJobs(
        this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(BackgroundJobOptions.SectionName);
        services.AddOptions<BackgroundJobOptions>().Bind(section);
        services.AddOptions<RetentionOptions>().Bind(configuration.GetSection(RetentionOptions.SectionName));
        services.AddScoped<IJobLock, PostgresJobLock>();
        services.AddScoped<DataRetention>();
        services.AddScoped<AuditPurgeReview>();

        // 不用 section.Get：值為 null 時 binder 會把 Enabled 綁成 false。
        if (!section.GetValue(nameof(BackgroundJobOptions.Enabled), true))
            return services;

        services.AddHostedService<OutboxRelayBackgroundService>();
        services.AddHostedService<DeadLetterRetryBackgroundService>();
        services.AddHostedService<KeyLifecycleJobsBackgroundService>();
        services.AddHostedService<KeyNoticeBackgroundService>();
        services.AddHostedService<AuditExportBackgroundService>();
        services.AddHostedService<ValidationTelemetryBackgroundService>();
        services.AddHostedService<SecurityEventBackgroundService>();
        services.AddHostedService<DetectionBackgroundService>();
        services.AddHostedService<SecurityAlertBackgroundService>();
        services.AddHostedService<UsageBaselineBackgroundService>();
        services.AddHostedService<RetentionBackgroundService>();
        services.AddHostedService<SignatureNonceCleanupBackgroundService>();

        return services;
    }
}
