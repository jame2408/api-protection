using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using AccessPolicyEntity = ApiKeyManagement.AccessPolicy.Domain.AccessPolicy;

namespace ApiKeyManagement.AccessPolicy.Application;

public class AccessPolicyService(IAccessPolicyRepository repository, TimeProvider clock)
    : IAccessPolicyService
{
    public Task<Guid> CreateDefaultPolicyAsync(
        Guid keyId, string tenantId, CancellationToken cancel = default)
    {
        var policy = AccessPolicyEntity.CreateDefault(keyId, tenantId, clock.GetUtcNow());
        repository.Add(policy);
        return Task.FromResult(policy.Id);
    }
}
