using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.ResumeKey;

public class ResumeKeyHandler(
    IApiKeyRepository keyRepository,
    IKeyNoticeRepository notices,
    TimeProvider clock
) : IResumeKeyHandler
{
    public async Task<Result<ResumeKeyResponse, Failure>> HandleAsync(
        ResumeKeyCommand command, CancellationToken cancel = default)
    {
        // 1. Guard: key exists (tenantId + keyId). No actor-type guard here — the human-only rule
        // constrains Suspend (api-spec.md §3.2.5), not Resume; Resume
        // has no equivalent restriction and this feature has no System-resume scenario.
        var apiKey = await keyRepository.GetByIdAsync(command.KeyId, command.TenantId, cancel);
        if (apiKey is null)
            return FailureProvider.CreateFailure(ResumeKeyFailureCodes.KeyNotFound);

        // AI 代理人只能動 Sandbox 金鑰（ADR-062 §3）。
        if (ApiKey.RefusedToAgent(command.ResumedBy.Agent is not null, apiKey.Environment) is { } refused)
            return refused;

        // 2. Guard: must be Suspended
        if (apiKey.Status != ApiKeyStatus.Suspended)
            return FailureProvider.CreateFailure(ResumeKeyFailureCodes.InvalidStateTransition);

        // 3. Guard: a tenant cannot lift a suspension imposed at security level.
        if (apiKey.SuspendedBySecurity && !command.BySecurity)
            return FailureProvider.CreateFailure(ResumeKeyFailureCodes.RequiresSecurityAdmin);

        // 4. Transition, persist
        // 恢復後重新起算閒置。先寫這一筆：之後存檔失敗只會讓通知晚一些，反過來則可能立刻又被暫停。
        await notices.RestartIdlePeriodAsync(apiKey.Id, clock.GetUtcNow(), cancel);
        apiKey.Resume(command.ResumedBy);
        await keyRepository.UpdateAsync(apiKey, cancel);

        return new ResumeKeyResponse(
            KeyId: apiKey.Id,
            LifecycleStatus: apiKey.Status,
            ResumedBy: command.ResumedBy.Id);
    }
}
