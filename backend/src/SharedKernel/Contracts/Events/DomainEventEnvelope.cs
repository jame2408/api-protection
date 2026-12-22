using System.Text.Json;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.SharedKernel.Contracts.Events;

/// <summary>
/// The single message every domain event is published as (ADR-032 §2;
/// context-integration-spec §3). Consumers deduplicate on <paramref name="EventId"/>.
/// </summary>
/// <param name="TenantId">Null only for rows written before the envelope existed.</param>
/// <param name="Version">Increases within one aggregate; not contiguous.</param>
public sealed record DomainEventEnvelope(
    Guid EventId,
    string EventType,
    string AggregateId,
    string AggregateType,
    string? TenantId,
    DateTimeOffset OccurredAt,
    long Version,
    Guid CorrelationId,
    Guid? CausationId,
    EventActor Actor,
    EventContext Context,
    JsonElement Payload);

public sealed record EventActor(ActorType Type, string Id, string Name)
{
    public static readonly EventActor System = new(ActorType.System, "system", "system");
}

public sealed record EventContext(string? SourceIp, string? UserAgent, string? RequestId)
{
    public static readonly EventContext None = new(null, null, null);
}
