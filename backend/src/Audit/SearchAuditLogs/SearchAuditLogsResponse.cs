namespace ApiKeyManagement.Audit.SearchAuditLogs;

public record SearchAuditLogsResponse(
    IReadOnlyList<AuditEntryView> Entries, string? NextCursor, int TotalCount);
