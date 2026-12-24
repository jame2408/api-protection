using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.CompleteGracePeriod;

public class CompleteGracePeriodHandler(
    IApiKeyRepository keyRepository,
    TimeProvider clock
) : ICompleteGracePeriodHandler
{
    public async Task<Result<CompleteGracePeriodResponse, Failure>> HandleAsync(
        CompleteGracePeriodCommand command, CancellationToken cancel = default)
    {
        // 1. Guard: key exists (tenantId + keyId).
        var key = await keyRepository.GetByIdAsync(command.KeyId, command.TenantId, cancel);
        if (key is null)
            return FailureProvider.CreateFailure(CompleteGracePeriodFailureCodes.KeyNotFound);

        // 2. Guard: rotating; suspending the key does not stop the clock.
        if (!key.HasRotationInProgress)
            return FailureProvider.CreateFailure(CompleteGracePeriodFailureCodes.InvalidStateTransition);

        var now = clock.GetUtcNow();

        // 3. Guard: now >= GraceDeadline (mirrors RotateKeyHandler's guard-order precedent for its
        //    analogous "expired" check). GraceDeadline is nullable (ApiKey.cs) — a Rotating key
        //    without a deadline is corrupt data, not a due-for-completion signal, so null is
        //    treated as "not yet due" (reject completion) rather than "unconditionally due":
        //    leaving it stuck in Rotating is the safer failure mode than silently revoking it.
        if (key.GraceDeadline is null || now < key.GraceDeadline)
            return FailureProvider.CreateFailure(CompleteGracePeriodFailureCodes.GracePeriodNotReached);

        // INV-2 guarantees SuccessorKeyId is non-null while Status is Rotating (ApiKey.cs
        // CompleteGracePeriod doc comment) — captured before the domain method clears it, since
        // the response needs it.
        var successorKeyId = key.SuccessorKeyId!.Value;

        // detailed-design C9 side effect "清除雙向關聯" — CompleteGracePeriod only clears this
        // key's own SuccessorKeyId; the successor's PredecessorKeyId is the other half, cleared
        // here the same way RevokeKeyHandler clears it for its analogous Rotating → Revoked
        // transition (RevokeKeyHandler.cs step 4, design-doc.md T6). A missing successor points at
        // data corruption outside this scenario's scope, so we skip silently rather than fail the
        // completion.
        var successor = await keyRepository.GetByIdAsync(successorKeyId, command.TenantId, cancel);

        key.CompleteGracePeriod(now);
        successor?.ClearPredecessorLink();

        // 同一次存檔寫入兩把，衝突時不會只完成一半。
        await keyRepository.UpdateAsync(key, cancel);

        return new CompleteGracePeriodResponse(key.Id, successorKeyId);
    }
}
