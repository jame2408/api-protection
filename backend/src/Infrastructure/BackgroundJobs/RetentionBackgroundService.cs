using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Daily trigger of <see cref="DataRetention"/>.</summary>
public sealed class RetentionBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<BackgroundJobOptions> options,
    ILogger<RetentionBackgroundService> logger)
    : PollingBackgroundService(scopeFactory, options.Value.RetentionInterval, logger)
{
    protected override async Task RunOnceAsync(CancellationToken cancel)
    {
        await RunJobAsync(
            "data retention",
            services => services.GetRequiredService<DataRetention>().PurgeAsync(cancel),
            cancel);
        // 分開跑：清理失敗時仍要檢查。
        await RunJobAsync(
            "audit purge review",
            services => services.GetRequiredService<AuditPurgeReview>().RunAsync(cancel),
            cancel);
    }
}
