using ApiKeyManagement.Infrastructure.Persistence.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Every minute, on one instance at a time: forgets nonces that can no longer matter.</summary>
public sealed class SignatureNonceCleanupBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<BackgroundJobOptions> options,
    TimeProvider clock,
    ILogger<SignatureNonceCleanupBackgroundService> logger)
    : PollingBackgroundService(scopeFactory, options.Value.SignatureNonceCleanupInterval, logger)
{
    protected override Task RunOnceAsync(CancellationToken cancel) => RunJobAsync(
        "signature nonce cleanup",
        services => services.GetRequiredService<SignatureNonceStore>().DeleteExpiredAsync(clock.GetUtcNow(), cancel),
        cancel);
}
