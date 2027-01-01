using ApiKeyManagement.Monitoring.Domain;

namespace ApiKeyManagement.Monitoring.AcknowledgeAlert;

// api-spec.md §3.4.6.
public record AcknowledgeAlertResponse(
    Guid AlertId, AlertStatus Status, string AcknowledgedBy, DateTimeOffset AcknowledgedAt);
