namespace ApiKeyManagement.Audit.RequestAuditExport;

// api-spec.md §3.5.2 Response.
public record RequestAuditExportResponse(string ExportId, string Status, DateTimeOffset EstimatedCompletionAt);
