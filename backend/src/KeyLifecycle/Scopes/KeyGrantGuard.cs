using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Scopes;

/// <summary>
/// Whether a consumer may get a key with these scopes (ADR-035 §3): another team's scope needs a
/// grant; scopes nobody owns and the consumer team's own do not.
/// </summary>
public class KeyGrantGuard(
    IScopeRegistry scopeRegistry,
    ITeamDirectory teams,
    IAccessGrantValidator grantValidator,
    IApiKeyRepository keys)
{
    /// <returns>The grant the key is issued under, if any.</returns>
    public async Task<Result<Guid?, Failure>> CheckAsync(
        Guid? grantId, string tenantId, string consumerId, IReadOnlyList<string> scopes,
        CancellationToken cancel = default)
    {
        if (grantId is { } id)
        {
            // 呼叫端在交易內：鎖到 commit 為止，收回不會插在驗證與寫入之間。
            await keys.LockGrantAsync(id, cancel);
            var validation = await grantValidator.ValidateAsync(id, tenantId, consumerId, scopes, cancel);
            if (!validation.IsValid)
                return FailureProvider.CreateFailure(validation.ErrorCode!);
        }
        else
        {
            var owners = await scopeRegistry.ListOwnerIdsAsync(scopes, cancel);
            if (owners.Count == 0)
                return grantId;

            var ownTeamId = await teams.FindTeamIdByConsumerAsync(tenantId, consumerId, cancel);
            if (owners.Any(owner => owner != ownTeamId))
                return FailureProvider.CreateFailure(AccessGrantValidationFailureCodes.ScopeNotGranted);
        }

        return grantId;
    }
}
