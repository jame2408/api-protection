using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using AccessPolicyEntity = ApiKeyManagement.AccessPolicy.Domain.AccessPolicy;

namespace ApiKeyManagement.AccessPolicy.Application;

public class AccessPolicyService(IAccessPolicyRepository repository, TimeProvider clock)
    : IAccessPolicyService
{
    public async Task<CreatePolicyResult> CreateDefaultPolicyAsync(
        Guid keyId, string tenantId, CancellationToken cancel = default)
    {
        // INV-1：金鑰與 Policy 1:1（DB 唯一索引為最後防線）。
        if (await repository.ExistsForKeyAsync(keyId, cancel))
        {
            return CreatePolicyResult.Rejected(AccessPolicyFailureCodes.PolicyAlreadyExists);
        }

        var policy = AccessPolicyEntity.CreateDefault(keyId, tenantId, clock.GetUtcNow());
        repository.Add(policy);
        return CreatePolicyResult.Created(policy.Id);
    }
}
