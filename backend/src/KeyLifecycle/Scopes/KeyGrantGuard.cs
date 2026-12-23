using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Scopes;

/// <summary>
/// Whether a consumer may get a key with these scopes (ADR-035 §3): another team's scope needs a
/// grant; scopes nobody owns and the consumer team's own do not.
/// </summary>
public class KeyGrantGuard(IScopeRegistry scopeRegistry, ITeamDirectory teams)
{
    /// <returns>The grant the key is issued under, if any.</returns>
    public async Task<Result<Guid?, Failure>> CheckAsync(
        Guid? grantId, string tenantId, string consumerId, IReadOnlyList<string> scopes,
        CancellationToken cancel = default)
    {
        if (grantId is null)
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
