using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.RevokeKey;

public class RevokeKeyHandler(
    IApiKeyRepository keyRepository
) : IRevokeKeyHandler
{
    public async Task<Result<RevokeKeyResponse, Failure>> HandleAsync(
        RevokeKeyCommand command, CancellationToken cancel = default)
    {
        // 1. Guard: key exists (tenantId + keyId)
        var apiKey = await keyRepository.GetByIdAsync(command.KeyId, command.TenantId, cancel);
        if (apiKey is null)
            return FailureProvider.CreateFailure(RevokeKeyFailureCodes.KeyNotFound);

        // AI 代理人只能動 Sandbox 金鑰（ADR-062 §3）。
        if (ApiKey.RefusedToAgent(command.RevokedBy.Agent is not null, apiKey.Environment) is { } refused)
            return refused;

        // 2. Guard: reason required (INV-7)
        if (string.IsNullOrWhiteSpace(command.Reason))
            return FailureProvider.CreateFailure(RevokeKeyFailureCodes.ValidationErrorReasonEmpty);
        if (command.Reason.Length > InputLimits.MaxTextLength)
            return FailureProvider.CreateFailure(RevokeKeyFailureCodes.ValidationErrorReasonTooLong);

        // 3. Guard: terminal state (Revoked / Expired can't be revoked again)
        if (apiKey.Status is ApiKeyStatus.Revoked or ApiKeyStatus.Expired)
            return FailureProvider.CreateFailure(RevokeKeyFailureCodes.KeyInTerminalState);

        // 4. Capture previous status + successor link, transition, persist.
        //    Rotating → Revoked also clears the successor's predecessor link,
        //    in the same save so a write conflict cannot leave half of it behind. A missing
        //    successor points at data corruption outside this scenario's scope, so we skip it.
        var previousStatus = apiKey.Status;
        var successor = apiKey.SuccessorKeyId is { } successorId
            ? await keyRepository.GetByIdAsync(successorId, command.TenantId, cancel)
            : null;
        apiKey.Revoke(command.Reason, command.RevokedBy);
        successor?.ClearPredecessorLink();
        await keyRepository.UpdateAsync(apiKey, cancel);

        return new RevokeKeyResponse(
            KeyId: apiKey.Id,
            PreviousStatus: previousStatus,
            LifecycleStatus: apiKey.Status,
            RevokedBy: command.RevokedBy.Id,
            Reason: command.Reason);
    }
}
