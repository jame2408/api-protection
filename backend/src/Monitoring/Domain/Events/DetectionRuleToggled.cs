using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain.Events;

public record DetectionRuleToggled(
    Guid EventId,
    DateTimeOffset OccurredAt,
    bool PreviousIsActive,
    bool IsActive,
    string TenantId
) : ITenantScopedEvent;
