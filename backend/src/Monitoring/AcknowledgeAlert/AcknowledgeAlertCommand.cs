using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.AcknowledgeAlert;

public record AcknowledgeAlertCommand(string TenantId, Guid AlertId, Actor Actor);
