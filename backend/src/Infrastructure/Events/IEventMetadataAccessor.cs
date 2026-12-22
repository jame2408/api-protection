using ApiKeyManagement.SharedKernel.Contracts.Events;

namespace ApiKeyManagement.Infrastructure.Events;

public sealed record EventMetadata(EventActor Actor, Guid CorrelationId, Guid? CausationId, EventContext Context);

/// <summary>
/// Envelope metadata only (ADR-032 §1); business rules take their actor as an explicit
/// parameter (ADR-024 §3).
/// </summary>
public interface IEventMetadataAccessor
{
    EventMetadata Current { get; }
}
