using ApiKeyManagement.Audit.Domain;

namespace ApiKeyManagement.Audit.GetAuditExport;

/// <param name="Content">The file in pieces; null until the export completes.</param>
public record GetAuditExportResponse(
    string ExportId,
    AuditExportStatus Status,
    AuditExportFormat Format,
    DateTimeOffset EstimatedCompletionAt,
    IAsyncEnumerable<string>? Content,
    string? FailureReason = null);
