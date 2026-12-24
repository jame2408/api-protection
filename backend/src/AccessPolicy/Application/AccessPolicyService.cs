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

    public async Task<CreatePolicyResult> CopyPolicyAsync(
        Guid sourceKeyId, Guid keyId, string tenantId, CancellationToken cancel = default)
    {
        var source = await repository.ReadByKeyIdAsync(sourceKeyId, tenantId, cancel);
        if (source is null)
        {
            return CreatePolicyResult.Rejected(AccessPolicyFailureCodes.SourcePolicyNotFound);
        }

        var policy = AccessPolicyEntity.CreateCopy(source, keyId, clock.GetUtcNow());
        repository.Add(policy);
        return CreatePolicyResult.Created(policy.Id);
    }
}
