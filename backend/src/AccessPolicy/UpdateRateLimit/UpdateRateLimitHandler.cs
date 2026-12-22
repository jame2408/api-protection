using ApiKeyManagement.AccessPolicy.Application;
using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.AccessPolicy.UpdateRateLimit;

public class UpdateRateLimitHandler(
    IAccessPolicyRepository repository,
    PolicyUpdateGuard guard,
    TimeProvider clock
) : IUpdateRateLimitHandler
{
    public async Task<Result<UpdateRateLimitResponse, Failure>> HandleAsync(
        UpdateRateLimitCommand command, CancellationToken cancel = default)
    {
        var loaded = await guard.LoadForUpdateAsync(
            command.KeyId, command.TenantId, command.ActorConsumerId, cancel);
        if (loaded.IsFailure)
            return loaded.Error;

        var policy = loaded.Value;

        var config = new RateLimitConfig(
            command.QuotaLimit, command.QuotaPeriod, command.RateLimit, command.BurstLimit);
        policy.UpdateRateLimit(config, clock.GetUtcNow());
        await repository.SaveChangesAsync(cancel);

        return new UpdateRateLimitResponse(policy.Id, policy.KeyId, policy.RateLimitConfig);
    }
}
