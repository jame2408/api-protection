using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.AccessPolicy.UpdateRateLimit;

public class UpdateRateLimitHandler(
    IAccessPolicyRepository repository,
    TimeProvider clock
) : IUpdateRateLimitHandler
{
    public async Task<Result<UpdateRateLimitResponse, Failure>> HandleAsync(
        UpdateRateLimitCommand command, CancellationToken cancel = default)
    {
        var policy = await repository.GetByKeyIdAsync(command.KeyId, command.TenantId, cancel);

        if (policy is null)
            return FailureProvider.CreateFailure(PolicyFailureCodes.PolicyNotFound);

        var config = new RateLimitConfig(
            command.QuotaLimit, command.QuotaPeriod, command.RateLimit, command.BurstLimit);
        policy.UpdateRateLimit(config, clock.GetUtcNow());
        await repository.SaveChangesAsync(cancel);

        return new UpdateRateLimitResponse(policy.Id, policy.KeyId, policy.RateLimitConfig);
    }
}
