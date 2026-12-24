using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain.Events;

/// <summary>Rules belong to no tenant; <paramref name="TenantId"/> is the reserved one.</summary>
public record DetectionRuleCreated(
    Guid EventId,
    DateTimeOffset OccurredAt,
    DetectionRuleSnapshot Rule,
    string TenantId
) : ITenantScopedEvent;
