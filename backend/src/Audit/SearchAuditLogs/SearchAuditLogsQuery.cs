using ApiKeyManagement.Audit.Domain;

namespace ApiKeyManagement.Audit.SearchAuditLogs;

public record SearchAuditLogsQuery(AuditFilter Filter, int? PageSize, string? Cursor);
