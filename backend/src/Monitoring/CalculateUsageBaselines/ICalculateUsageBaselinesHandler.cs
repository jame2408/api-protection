using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.CalculateUsageBaselines;

public interface ICalculateUsageBaselinesHandler
{
    Task<Result<CalculateUsageBaselinesResponse, Failure>> HandleAsync(CancellationToken cancel = default);
}
