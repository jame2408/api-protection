using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain.Events;

/// <summary>Payload per context-integration-spec §6.3; <paramref name="TimeDelta"/> is ISO 8601.</summary>
public sealed record ImpossibleTravelDetected(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid AlertId,
    Guid KeyId,
    Guid RuleId,
    Severity Severity,
    IReadOnlyList<TravelPoint> Locations,
    double TravelDistance,
    string TimeDelta
) : IDomainEvent;
