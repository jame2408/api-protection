using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.AccessPolicy.GetPolicy;

public class GetPolicyHandler(IAccessPolicyRepository repository, IKeyStatusQuery keyStatusQuery) : IGetPolicyHandler
{
    public async Task<Result<GetPolicyResponse, Failure>> HandleAsync(
        GetPolicyQuery query, CancellationToken cancel = default)
    {
        var policy = await repository.ReadByKeyIdAsync(query.KeyId, query.TenantId, cancel);
        var key = await keyStatusQuery.GetStatusAsync(query.KeyId, query.TenantId, cancel);
        if (policy is null || key is null)
            return FailureProvider.CreateFailure(PolicyFailureCodes.PolicyNotFound);

        if (query.ActorConsumerId is not null && query.ActorConsumerId != key.ConsumerId)
            return FailureProvider.CreateFailure(PolicyFailureCodes.Forbidden);

        return new GetPolicyResponse(
            policy.Id, policy.KeyId, policy.TenantId, policy.IpAllowlist, policy.RateLimitConfig);
    }
}
