namespace ApiKeyManagement.Audit.RequestAuditExport;

public record RequestAuditExportCommand(
    string TenantId, DateTimeOffset? TimeFrom, DateTimeOffset? TimeTo, string? Format, string RequestedBy);
