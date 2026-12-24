using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain.Events;

/// <param name="TenantId">The platform's: these alerts belong to no tenant.</param>
public record SecurityEventAlertAcknowledged(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string TenantId,
    string Type,
    string Target
) : ITenantScopedEvent;

public record SecurityEventAlertResolved(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string TenantId,
    string Type,
    string Target,
    string PreviousStatus,
    string Resolution
) : ITenantScopedEvent;
