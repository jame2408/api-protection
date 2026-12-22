using ApiKeyManagement.Audit.Domain;

namespace ApiKeyManagement.Audit.GetAuditExport;

/// <param name="Content">The file; null until the export completes.</param>
public record GetAuditExportResponse(
    string ExportId,
    AuditExportStatus Status,
    AuditExportFormat Format,
    DateTimeOffset EstimatedCompletionAt,
    string? Content,
    string? FailureReason = null);
