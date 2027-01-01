using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.SuspendKey;

public class SuspendKeyHandler(
    IApiKeyRepository keyRepository
) : ISuspendKeyHandler
{
    public async Task<Result<SuspendKeyResponse, Failure>> HandleAsync(
        SuspendKeyCommand command, CancellationToken cancel = default)
    {
        // 1. Guard: suspend is human-actor-only (ADR-024 §2) — zero-I/O check, fail-fast before
        // any repository access.
        if (command.SuspendedBy.Type == ActorType.System)
            return FailureProvider.CreateFailure(SuspendKeyFailureCodes.HumanActorRequired);

        // 2. Guard: key exists (tenantId + keyId)
        var apiKey = await keyRepository.GetByIdAsync(command.KeyId, command.TenantId, cancel);
        if (apiKey is null)
            return FailureProvider.CreateFailure(SuspendKeyFailureCodes.KeyNotFound);

        // AI 代理人只能動 Sandbox 金鑰（ADR-062 §3）。同一次輪替的兩把金鑰環境相同，不必另查搭檔。
        if (ApiKey.RefusedToAgent(command.SuspendedBy.Agent is not null, apiKey.Environment) is { } refused)
            return refused;

        // 3. Guard: reason required
        if (string.IsNullOrWhiteSpace(command.Reason))
            return FailureProvider.CreateFailure(SuspendKeyFailureCodes.ValidationErrorReasonEmpty);
        if (command.Reason.Length > InputLimits.MaxTextLength)
            return FailureProvider.CreateFailure(SuspendKeyFailureCodes.ValidationErrorReasonTooLong);

        // 4. Guard: Active or Rotating (INV-6), or a tenant suspension taken over by security level
        if (!apiKey.CanSuspend(command.BySecurity))
            return FailureProvider.CreateFailure(SuspendKeyFailureCodes.InvalidStateTransition);

        // 5. Transition, persist. A partner that cannot be suspended is skipped, never a failure.
        var partner = command.IncludeRotationPair ? await FindRotationPartnerAsync(apiKey, cancel) : null;
        if (partner?.CanSuspend(command.BySecurity) == false)
            partner = null;

        apiKey.Suspend(command.Reason, command.SuspendedBy, command.BySecurity);
        partner?.Suspend(command.Reason, command.SuspendedBy, command.BySecurity);
        // One save covers both, so a concurrent change to either rejects the whole suspension.
        await keyRepository.UpdateAsync(apiKey, cancel);

        return new SuspendKeyResponse(
            KeyId: apiKey.Id,
            LifecycleStatus: apiKey.Status,
            SuspendedBy: command.SuspendedBy.Id,
            Reason: command.Reason,
            PairedKeyId: partner?.Id);
    }

    private async Task<ApiKey?> FindRotationPartnerAsync(ApiKey apiKey, CancellationToken cancel)
    {
        if (apiKey.SuccessorKeyId is { } successorId)
            return await keyRepository.GetByIdAsync(successorId, apiKey.TenantId, cancel);
        if (apiKey.PredecessorKeyId is not { } predecessorId)
            return null;

        // The predecessor link outlives the rotation.
        var predecessor = await keyRepository.GetByIdAsync(predecessorId, apiKey.TenantId, cancel);
        return predecessor is { HasRotationInProgress: true } && predecessor.SuccessorKeyId == apiKey.Id
            ? predecessor
            : null;
    }
}
