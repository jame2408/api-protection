using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.NotifyKeyLeak;

public interface INotifyKeyLeakHandler
{
    Task<Result<NotifyKeyLeakResponse, Failure>> HandleAsync(
        DomainEventEnvelope envelope, CancellationToken cancel = default);
}
