using System.Text.Json;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.LockKey;

public class LockKeyHandler(
    IApiKeyRepository keyRepository
) : ILockKeyHandler
{
    private const int MaxEvidenceBytes = 16 * 1024;
    private const int MaxRuleIdLength = 200;

    public async Task<Result<LockKeyResponse, Failure>> HandleAsync(
        LockKeyCommand command, CancellationToken cancel = default)
    {
        // 1. Guard: the request itself, so a malformed one is told so whether or not the key exists.
        // 缺欄位時 JsonElement 是 Undefined，無法序列化進事件。
        if (string.IsNullOrWhiteSpace(command.TenantId)
            || string.IsNullOrWhiteSpace(command.RuleId)
            || string.IsNullOrWhiteSpace(command.Reason)
            || command.Evidence.ValueKind == JsonValueKind.Undefined)
        {
            return FailureProvider.CreateFailure(LockKeyFailureCodes.ValidationErrorRequiredField);
        }

        if (command.RuleId.Length > MaxRuleIdLength)
            return FailureProvider.CreateFailure(LockKeyFailureCodes.ValidationErrorRuleIdTooLong);
        if (InputLimits.IsTooLong(command.Reason))
            return FailureProvider.CreateFailure(LockKeyFailureCodes.ValidationErrorReasonTooLong);
        if (JsonSerializer.SerializeToUtf8Bytes(command.Evidence).Length > MaxEvidenceBytes)
            return FailureProvider.CreateFailure(LockKeyFailureCodes.ValidationErrorEvidenceTooLarge);

        var apiKey = await keyRepository.GetByIdAsync(command.KeyId, command.TenantId, cancel);
        if (apiKey is null)
            return FailureProvider.CreateFailure(LockKeyFailureCodes.KeyNotFound);

        // 2. Guard: must be Active. A rotating key is reported on its own because it stays usable.
        if (apiKey.Status == ApiKeyStatus.Rotating)
            return FailureProvider.CreateFailure(LockKeyFailureCodes.KeyRotating);

        // I6 §4.6 also distinguishes ALREADY_LOCKED / ALREADY_SUSPENDED /
        // TERMINAL sub-codes; collapsed here to a single code to match the scenario wording
        // ("金鑰狀態非 Active") — split into sub-codes if a future scenario needs it.
        if (apiKey.Status != ApiKeyStatus.Active)
            return FailureProvider.CreateFailure(LockKeyFailureCodes.InvalidStateTransition);

        // 3. Transition, persist. previousStatus captured before mutation; guard 2 guarantees
        // it is always Active here.
        var previousStatus = apiKey.Status;
        apiKey.Lock(command.RuleId, command.Reason, command.Evidence);
        await keyRepository.UpdateAsync(apiKey, cancel);

        return new LockKeyResponse(
            KeyId: apiKey.Id,
            PreviousStatus: previousStatus,
            LockedAt: DateTimeOffset.UtcNow);
    }
}
