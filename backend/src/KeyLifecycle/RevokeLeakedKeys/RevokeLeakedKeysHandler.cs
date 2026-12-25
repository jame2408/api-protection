using System.Runtime.ExceptionServices;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Domain.Exceptions;
using ApiKeyManagement.KeyLifecycle.RevokeKey;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.RevokeLeakedKeys;

// Composition over reimplementation: delegates each key's revocation to IRevokeKeyHandler so
// the batch path inherits its guards, successor cleanup, and KeyRevoked event for free
// (orchestrator design decision, tasks/checkpoint.md 19/46).
public class RevokeLeakedKeysHandler(
    IApiKeyRepository keyRepository,
    IRevokeKeyHandler revokeKeyHandler,
    IApiKeyHasher hasher,
    INotificationSender notifications
) : IRevokeLeakedKeysHandler
{
    private const int MaxAttempts = 3;

    public async Task<Result<RevokeLeakedKeysResponse, Failure>> HandleAsync(
        RevokeLeakedKeysCommand command, CancellationToken cancel = default)
    {
        // 1. Locate the leaked keys (no tenantId — Secret Scanner doesn't know the tenant).
        var located = command.ApiKey is not null
            ? await FindByRawKeyAsync(command.ApiKey, cancel)
            : await FindByPrefixAsync(command.KeyPrefix, cancel);
        if (located.IsFailure)
            return located.Error;

        // 衝突時 repository 會清掉追蹤狀態，所以只留識別碼，逐把重讀。
        var targets = located.Value.Select(k => (k.Id, k.TenantId)).ToList();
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

    private async Task<Result<List<ApiKey>, Failure>> FindByRawKeyAsync(
        string rawKey, CancellationToken cancel)
    {
        if (!ApiKeyFormat.IsWellFormed(rawKey))
            return FailureProvider.CreateFailure(RevokeLeakedKeysFailureCodes.ValidationErrorApiKeyFormat);

        var hash = hasher.ComputeHash(rawKey);
        var key = await keyRepository.GetByKeyHashAsync(hash, cancel);
        // 外洩的可能是換 pepper 之前發出的金鑰。
        if (key is null && hasher.ComputePreviousHash(rawKey) is { } previousHash)
        {
            hash = previousHash;
            key = await keyRepository.GetByKeyHashAsync(hash, cancel);
        }

        List<ApiKey> found =
            key is { Status: not (ApiKeyStatus.Revoked or ApiKeyStatus.Expired) } && key.MatchesHash(hash)
                ? [key]
                : [];

        return found;
    }

    /// <summary>A prefix shared by several tenants cannot tell whose key leaked, so nothing is revoked.</summary>
    private async Task<Result<List<ApiKey>, Failure>> FindByPrefixAsync(
        string? keyPrefix, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(keyPrefix))
            return FailureProvider.CreateFailure(RevokeLeakedKeysFailureCodes.ValidationErrorIdentifierRequired);

        var tenants = await keyRepository.GetTenantIdsByPrefixAsync(keyPrefix, cancel);
        if (tenants.Count <= 1)
        {
            var matching = await keyRepository.GetNonTerminalByPrefixAsync(keyPrefix, cancel);
            return matching.ToList();
        }

        await notifications.SendAsync(AmbiguousLeak(keyPrefix, tenants), cancel);

        return FailureProvider.CreateFailure(RevokeLeakedKeysFailureCodes.LeakedPrefixAmbiguous);
    }

    private static Notification AmbiguousLeak(string keyPrefix, IReadOnlyList<string> tenantIds) => new(
        string.Empty,
        "Leaked key needs manual handling",
        $"Prefix {keyPrefix} matches keys of {tenantIds.Count} tenants; nothing was revoked.",
        new Dictionary<string, string>
        {
            ["keyPrefix"] = keyPrefix,
            ["tenantIds"] = string.Join(',', tenantIds),
            ["severity"] = "Critical",
            ["recipientRole"] = "SecurityAdmin",
        });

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
