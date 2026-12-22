using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using AccessPolicyEntity = ApiKeyManagement.AccessPolicy.Domain.AccessPolicy;

namespace ApiKeyManagement.AccessPolicy.Application;

/// <summary>
/// Guards shared by every command that changes a key's policy, in order:
/// exists → actor owns the key → key not terminal (INV-2).
/// </summary>
public class PolicyUpdateGuard(IAccessPolicyRepository repository, IKeyStatusQuery keyStatusQuery)
{
    public async Task<Result<AccessPolicyEntity, Failure>> LoadForUpdateAsync(
        Guid keyId, string tenantId, string? actorConsumerId, CancellationToken cancel = default)
    {
        var policy = await repository.GetByKeyIdAsync(keyId, tenantId, cancel);
        var key = await keyStatusQuery.GetStatusAsync(keyId, tenantId, cancel);
        if (policy is null || key is null)
            return FailureProvider.CreateFailure(PolicyFailureCodes.PolicyNotFound);

        // ActorConsumerId 只有 Consumer token 帶有；其他角色不受「自身金鑰」限制。
        if (actorConsumerId is not null && actorConsumerId != key.ConsumerId)
            return FailureProvider.CreateFailure(PolicyFailureCodes.Forbidden);

        if (key.IsTerminal)
            return FailureProvider.CreateFailure(PolicyFailureCodes.KeyInTerminalState);

        return policy;
    }
}
