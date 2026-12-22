using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.TrackKeyLifecycle;

public interface ITrackKeyLifecycleHandler
{
    Task<Result<TrackKeyLifecycleResponse, Failure>> HandleAsync(
        DomainEventEnvelope envelope, CancellationToken cancel = default);
}
