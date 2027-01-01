using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace ApiKeyManagement.Audit.GetAuditExport;

/// <summary>What an export answers while there is no file to download (api-spec.md §3.5.3).</summary>
public sealed record AuditExportStatusView(
    string ExportId,
    [property: AllowedValues("Processing", "Failed", "Expired")]
    string Status,
    [property: Description("只在 Processing"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? EstimatedCompletionAt = null,
    [property: Description("只在 Failed"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? FailureReason = null);
