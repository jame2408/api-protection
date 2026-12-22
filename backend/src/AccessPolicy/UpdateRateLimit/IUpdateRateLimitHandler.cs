using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.AccessPolicy.UpdateRateLimit;

public interface IUpdateRateLimitHandler
{
    Task<Result<UpdateRateLimitResponse, Failure>> HandleAsync(
        UpdateRateLimitCommand command, CancellationToken cancel = default);
}
