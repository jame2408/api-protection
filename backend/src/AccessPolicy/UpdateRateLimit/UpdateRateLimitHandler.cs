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

        var config = RateLimitConfig.Create(
            command.QuotaLimit, command.QuotaPeriod, command.RateLimit, command.BurstLimit);
        if (config.IsFailure)
            return config.Error;

        policy.UpdateRateLimit(config.Value, clock.GetUtcNow());
        await repository.SaveChangesAsync(cancel);

        return new UpdateRateLimitResponse(policy.Id, policy.KeyId, policy.RateLimitConfig);
    }
}
