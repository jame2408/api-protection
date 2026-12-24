using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain.Events;

public record DetectionRuleUpdated(
    Guid EventId,
    DateTimeOffset OccurredAt,
    DetectionRuleSnapshot Before,
    DetectionRuleSnapshot After,
    string TenantId
) : ITenantScopedEvent;
