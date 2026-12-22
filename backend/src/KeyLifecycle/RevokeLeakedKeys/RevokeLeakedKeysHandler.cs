using System.Runtime.ExceptionServices;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Domain.Exceptions;
using ApiKeyManagement.KeyLifecycle.RevokeKey;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.RevokeLeakedKeys;

// Composition over reimplementation: delegates each key's revocation to IRevokeKeyHandler so
// the batch path inherits its guards, successor cleanup, and KeyRevoked event for free
// (orchestrator design decision, tasks/checkpoint.md 19/46).
public class RevokeLeakedKeysHandler(
    IApiKeyRepository keyRepository,
    IRevokeKeyHandler revokeKeyHandler
) : IRevokeLeakedKeysHandler
{
    private const int MaxAttempts = 3;

    public async Task<Result<RevokeLeakedKeysResponse, Failure>> HandleAsync(
        RevokeLeakedKeysCommand command, CancellationToken cancel = default)
    {
        // 1. Global scan by prefix (no tenantId — Secret Scanner doesn't know the tenant).
        var matchingKeys = await keyRepository.GetNonTerminalByPrefixAsync(command.KeyPrefix, cancel);

        // 衝突時 repository 會清掉追蹤狀態，所以只留識別碼，逐把重讀。
        var targets = matchingKeys.Select(k => (k.Id, k.TenantId)).ToList();
        var revokedKeys = new List<RevokedKeySummary>(targets.Count);
        KeyWriteConflictException? unresolved = null;

        // 2. Sequential, not parallel: all keys share this request's single DbContext, which
        //    is not safe for concurrent operations.
        foreach (var (keyId, tenantId) in targets)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    var result = await RevokeAsync(keyId, tenantId, command.RevokedBy, cancel);
                    if (result.IsFailure)
                        return result.Error;

                    revokedKeys.Add(result.Value);
                    break;
                }
                catch (KeyWriteConflictException ex) when (attempt == MaxAttempts)
                {
                    unresolved = ex;
                    break;
                }
                catch (KeyWriteConflictException)
                {
                    // 重讀後再試：外洩的金鑰不能因為別人剛好在寫入就漏撤。
                }
            }
        }

        // 其餘金鑰都處理完才回報衝突（409），呼叫端重送時只剩沒撤掉的那幾把。
        if (unresolved is not null)
            ExceptionDispatchInfo.Capture(unresolved).Throw();

        return new RevokeLeakedKeysResponse(revokedKeys);
    }

    private async Task<Result<RevokedKeySummary, Failure>> RevokeAsync(
        Guid keyId, string tenantId, Actor revokedBy, CancellationToken cancel)
    {
        var key = (await keyRepository.GetByIdAsync(keyId, tenantId, cancel))!; // 金鑰不會被刪除

        // 通知事件掛在同一個追蹤中的實體上，和撤銷一起落庫，不會只成功一半。
        key.NotifyLeakDetected();

        // 掃描之後被別人先撤銷或到期：不用再撤，但外洩仍要通知。
        if (key.Status is ApiKeyStatus.Revoked or ApiKeyStatus.Expired)
        {
            await keyRepository.UpdateAsync(key, cancel);
        }
        else
        {
            var revoked = await revokeKeyHandler.HandleAsync(
                new RevokeKeyCommand(tenantId, keyId, ApiKey.LeakedInPublicRepositoryReason, revokedBy),
                cancel);
            if (revoked.IsFailure)
                return revoked.Error;
        }

        return new RevokedKeySummary(key.Id, key.Status);
    }
}
