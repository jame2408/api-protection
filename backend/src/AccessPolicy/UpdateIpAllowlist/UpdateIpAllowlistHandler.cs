using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.AccessPolicy.UpdateIpAllowlist;

public class UpdateIpAllowlistHandler(
    IAccessPolicyRepository repository,
    IKeyStatusQuery keyStatusQuery,
    TimeProvider clock
) : IUpdateIpAllowlistHandler
{
    public async Task<Result<UpdateIpAllowlistResponse, Failure>> HandleAsync(
        UpdateIpAllowlistCommand command, CancellationToken cancel = default)
    {
        var policy = await repository.GetByKeyIdAsync(command.KeyId, command.TenantId, cancel);

        var key = await keyStatusQuery.GetStatusAsync(command.KeyId, command.TenantId, cancel);
        if (policy is null || key is null)
            return FailureProvider.CreateFailure(PolicyFailureCodes.PolicyNotFound);

        // ActorConsumerId 只有 Consumer token 帶有；其他角色不受「自身金鑰」限制。
        if (command.ActorConsumerId is not null && command.ActorConsumerId != key.ConsumerId)
            return FailureProvider.CreateFailure(PolicyFailureCodes.Forbidden);

        if (key.IsTerminal)
            return FailureProvider.CreateFailure(PolicyFailureCodes.KeyInTerminalState);

        if (command.IpAllowlist is null)
            return FailureProvider.CreateFailure(PolicyFailureCodes.ValidationErrorIpAllowlistRequired);

        var ranges = new List<CidrRange>(command.IpAllowlist.Count);
        foreach (var entry in command.IpAllowlist)
        {
            var range = CidrRange.Parse(entry);
            if (range.IsFailure)
                return range.Error;

            ranges.Add(range.Value);
        }

        policy.UpdateIpAllowlist(ranges, clock.GetUtcNow());
        await repository.SaveChangesAsync(cancel);

        return new UpdateIpAllowlistResponse(policy.Id, policy.KeyId, policy.IpAllowlist);
    }
}
