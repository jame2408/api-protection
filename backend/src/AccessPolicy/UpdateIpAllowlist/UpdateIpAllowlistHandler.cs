using ApiKeyManagement.AccessPolicy.Application;
using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.AccessPolicy.UpdateIpAllowlist;

public class UpdateIpAllowlistHandler(
    IAccessPolicyRepository repository,
    PolicyUpdateGuard guard,
    TimeProvider clock
) : IUpdateIpAllowlistHandler
{
    public async Task<Result<UpdateIpAllowlistResponse, Failure>> HandleAsync(
        UpdateIpAllowlistCommand command, CancellationToken cancel = default)
    {
        var loaded = await guard.LoadForUpdateAsync(
            command.KeyId, command.TenantId, command.ActorConsumerId, cancel);
        if (loaded.IsFailure)
            return loaded.Error;

        var policy = loaded.Value;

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
