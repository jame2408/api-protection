using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Domain.Exceptions;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.CompleteGracePeriod;

// System Agent Job entry point (api-spec.md §3.1 does not expose this BC as HTTP; §3.4 matrix
// marks it "❌ System Agent Job") — this handler IS the trigger surface, invoked directly via DI,
// not behind an endpoint. No HostedService/timer wrapper is built this round: no scenario
// asserts periodic scheduling; the first scheduled-consumer verification point is tracked at the
// orchestrator/checkpoint level.
public class CompleteGracePeriodScanHandler(
    IApiKeyRepository keyRepository,
    ICompleteGracePeriodHandler completeGracePeriodHandler
) : ICompleteGracePeriodScanHandler
{
    public async Task<Result<CompleteGracePeriodScanResponse, Failure>> HandleAsync(
        CancellationToken cancel = default)
    {
        // Query filters by Status only — the deadline predicate lives solely in the per-key
        // handler's guard (CompleteGracePeriodHandler.cs), so this scan delegates every
        // Rotating key it finds.
        var rotatingKeys = await keyRepository.GetRotatingAsync(cancel);

        var completedCount = 0;
        var conflicted = new List<Guid>();
        foreach (var command in rotatingKeys.Select(k => new CompleteGracePeriodCommand(k.Id, k.TenantId)).ToList())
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
