using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Domain.Exceptions;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.CompleteGracePeriod;

// No HTTP endpoint: KeyLifecycleJobsBackgroundService runs it on a schedule.
public class CompleteGracePeriodScanHandler(
    IApiKeyRepository keyRepository,
    ICompleteGracePeriodHandler completeGracePeriodHandler,
    TimeProvider clock
) : ICompleteGracePeriodScanHandler
{
    public async Task<Result<CompleteGracePeriodScanResponse, Failure>> HandleAsync(
        CancellationToken cancel = default)
    {
        // Only the keys that are due: this runs every minute, while a key stays Rotating for the whole
        // grace period. The per-key handler still guards the deadline itself.
        var dueKeys = await keyRepository.GetGraceExpiredAsync(clock.GetUtcNow(), cancel);

        var completedCount = 0;
        var conflicted = new List<Guid>();
        foreach (var command in dueKeys.Select(k => new CompleteGracePeriodCommand(k.Id, k.TenantId)).ToList())
        {
            try
            {
                var result = await completeGracePeriodHandler.HandleAsync(command, cancel);

                if (result.IsSuccess)
                    completedCount++;
            }
            catch (KeyWriteConflictException)
            {
                // 下一輪掃描會再撿到；這把不能擋住後面的。
                conflicted.Add(command.KeyId);
            }
        }

        // Always Ok (CompleteGracePeriodScanResponse.cs) — zero completions from an empty or
        // all-guarded-out Rotating set is a successful scan, not a failure.
        return new CompleteGracePeriodScanResponse(completedCount, conflicted);
    }
}
