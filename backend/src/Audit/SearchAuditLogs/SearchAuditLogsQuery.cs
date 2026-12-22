namespace ApiKeyManagement.Audit.SearchAuditLogs;

public record SearchAuditLogsQuery(string TenantId, int? PageSize);
