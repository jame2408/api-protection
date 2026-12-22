using ApiKeyManagement.Monitoring.Domain;

namespace ApiKeyManagement.Monitoring.ResolveAlert;

// api-spec.md §3.4.7 Response.
public record ResolveAlertResponse(
    Guid AlertId, AlertStatus Status, string ResolvedBy, string Resolution, DateTimeOffset ResolvedAt);
