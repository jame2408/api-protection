using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Domain.Exceptions;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.ExpireKey;

// No HTTP endpoint: KeyLifecycleJobsBackgroundService runs it on a schedule. The repository query
// already leaves out keys that are terminal or not yet due, so there is no per-key guard to repeat.
public class ExpireKeyScanHandler(
    IApiKeyRepository keyRepository,
    TimeProvider clock
) : IExpireKeyScanHandler
{
    public async Task<Result<ExpireKeyScanResponse, Failure>> HandleAsync(
        CancellationToken cancel = default)
    {
        var now = clock.GetUtcNow();

        var dueKeys = await keyRepository.GetExpiredNonTerminalAsync(now, cancel);

        // 衝突時 repository 會清掉追蹤狀態，所以只留識別碼，逐把重讀。
        var targets = dueKeys.Select(k => (k.Id, k.TenantId)).ToList();

        var processedCount = 0;
        var conflicted = new List<Guid>();
        foreach (var (keyId, tenantId) in targets)
        {
            var key = await keyRepository.GetByIdAsync(keyId, tenantId, cancel);
            if (key is null || key.Status is ApiKeyStatus.Revoked or ApiKeyStatus.Expired)
                continue;

            key.Expire(now);
            try
            {
                await keyRepository.UpdateAsync(key, cancel);
                processedCount++;
            }
            catch (KeyWriteConflictException)
            {
                // 下一輪掃描會再撿到；這把不能擋住後面的。
                conflicted.Add(keyId);
            }
        }

        // Always Ok (ExpireKeyScanResponse.cs) — zero transitions from an empty due set is a
        // successful scan, not a failure.
        return new ExpireKeyScanResponse(processedCount, conflicted);
    }
}
