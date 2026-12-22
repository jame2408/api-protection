using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.ResolveAlert;

public record ResolveAlertCommand(string TenantId, Guid AlertId, Actor Actor, string? Resolution);
