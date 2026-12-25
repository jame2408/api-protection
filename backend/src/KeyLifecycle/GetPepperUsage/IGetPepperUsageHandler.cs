using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.GetPepperUsage;

public interface IGetPepperUsageHandler
{
    Task<Result<PepperUsageResponse, Failure>> HandleAsync(CancellationToken cancel = default);
}
