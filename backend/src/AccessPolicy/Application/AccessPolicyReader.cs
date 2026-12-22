using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.AccessPolicy.Application;

public class AccessPolicyReader(IAccessPolicyRepository repository) : IAccessPolicyReader
{
    public async Task<AccessPolicyDecision?> EvaluateAsync(
        Guid keyId, string tenantId, string? sourceIp, CancellationToken cancel = default)
    {
        var policy = await repository.ReadByKeyIdAsync(keyId, tenantId, cancel);

        return policy is null
            ? null
            : new AccessPolicyDecision(policy.AllowsSourceIp(sourceIp));
    }
}
