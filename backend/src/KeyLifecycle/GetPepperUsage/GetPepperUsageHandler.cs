using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.GetPepperUsage;

/// <summary>Tells operators when the previous pepper can be removed.</summary>
public class GetPepperUsageHandler(
    IApiKeyReadRepository keys, IApiKeyHasher hasher, TimeProvider clock) : IGetPepperUsageHandler
{
    public async Task<Result<PepperUsageResponse, Failure>> HandleAsync(CancellationToken cancel = default)
    {
        var tenants = await keys.CountUsableKeysOnOtherPeppersAsync(
            hasher.PepperVersion, clock.GetUtcNow(), cancel);

        return new PepperUsageResponse(hasher.HasPreviousPepper, tenants.Sum(t => t.Keys), tenants);
    }
}
