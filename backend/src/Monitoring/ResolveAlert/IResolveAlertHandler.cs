using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.ResolveAlert;

public interface IResolveAlertHandler
{
    Task<Result<ResolveAlertResponse, Failure>> HandleAsync(
        ResolveAlertCommand command, CancellationToken cancel = default);
}
