using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.AccessPolicy.UpdateIpAllowlist;

public class UpdateIpAllowlistHandler(
    IAccessPolicyRepository repository,
    TimeProvider clock
) : IUpdateIpAllowlistHandler
{
    public async Task<Result<UpdateIpAllowlistResponse, Failure>> HandleAsync(
        UpdateIpAllowlistCommand command, CancellationToken cancel = default)
    {
        var policy = await repository.GetByKeyIdAsync(command.KeyId, command.TenantId, cancel);

        if (policy is null)
            return FailureProvider.CreateFailure(PolicyFailureCodes.PolicyNotFound);

        policy.UpdateIpAllowlist(command.IpAllowlist, clock.GetUtcNow());
        await repository.SaveChangesAsync(cancel);

        return new UpdateIpAllowlistResponse(policy.Id, policy.KeyId, policy.IpAllowlist);
    }
}
