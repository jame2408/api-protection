using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace ApiKeyManagement.Audit.RequestAuditExport;

// api-spec.md §3.5.2.
public record RequestAuditExportResponse(
    [property: Description("用來查詢進度與下載的 ID")]
    string ExportId,
    [property: AllowedValues("Processing")]
    string Status,
    DateTimeOffset EstimatedCompletionAt);
