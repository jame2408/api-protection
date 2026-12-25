using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.UnlockKey;

public class UnlockKeyHandler(
    IApiKeyRepository keyRepository,
    IKeyNoticeRepository notices,
    TimeProvider clock
) : IUnlockKeyHandler
{
    public async Task<Result<UnlockKeyResponse, Failure>> HandleAsync(
        UnlockKeyCommand command, CancellationToken cancel = default)
    {
        // 1. Guard: key exists (tenantId + keyId).
        var apiKey = await keyRepository.GetByIdAsync(command.KeyId, command.TenantId, cancel);
        if (apiKey is null)
            return FailureProvider.CreateFailure(UnlockKeyFailureCodes.KeyNotFound);

        // 2. Guard: must be Locked
        if (apiKey.Status != ApiKeyStatus.Locked)
            return FailureProvider.CreateFailure(UnlockKeyFailureCodes.InvalidStateTransition);

        // 3. Transition, persist
        // 恢復後重新起算閒置。先寫這一筆：之後存檔失敗只會讓通知晚一些，反過來則可能立刻又被暫停。
        await notices.RestartIdlePeriodAsync(apiKey.Id, clock.GetUtcNow(), cancel);
        apiKey.Unlock(command.UnlockedBy);
        await keyRepository.UpdateAsync(apiKey, cancel);

        return new UnlockKeyResponse(
            KeyId: apiKey.Id,
            LifecycleStatus: apiKey.Status,
            UnlockedBy: command.UnlockedBy.Id);
    }
}
