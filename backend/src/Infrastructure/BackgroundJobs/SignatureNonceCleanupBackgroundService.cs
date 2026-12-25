using ApiKeyManagement.Infrastructure.Persistence.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>
/// Every minute, on one instance at a time: forgets nonces and signed-out tokens that can no longer matter.
/// </summary>
public sealed class SignatureNonceCleanupBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<BackgroundJobOptions> options,
    TimeProvider clock,
    ILogger<SignatureNonceCleanupBackgroundService> logger)
    : PollingBackgroundService(scopeFactory, options.Value.SignatureNonceCleanupInterval, logger)
{
    protected override async Task RunOnceAsync(CancellationToken cancel)
    {
        await RunJobAsync(
            "signature nonce cleanup",
            services => services.GetRequiredService<SignatureNonceStore>()
                .DeleteExpiredAsync(clock.GetUtcNow(), cancel),
            cancel);
        await RunJobAsync(
            "revoked token cleanup",
            services => services.GetRequiredService<RevokedTokenStore>()
                .DeleteExpiredAsync(clock.GetUtcNow(), cancel),
            cancel);
    }
}
