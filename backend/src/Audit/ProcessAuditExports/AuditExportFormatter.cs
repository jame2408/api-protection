using System.Globalization;
using System.Text;
using System.Text.Json;
using ApiKeyManagement.Audit.Domain;

namespace ApiKeyManagement.Audit.ProcessAuditExports;

internal static class AuditExportFormatter
{
    private static readonly (string Name, Func<AuditEntry, string?> Value)[] Columns =
    [
        ("eventId", e => e.EventId.ToString()),
        ("tenantId", e => e.TenantId),
        ("occurredAt", e => e.OccurredAt.ToString("O", CultureInfo.InvariantCulture)),
        ("actorType", e => e.ActorType),
        ("actorId", e => e.ActorId),
        ("actorName", e => e.ActorName),
        ("action", e => e.Action),
        ("resourceType", e => e.ResourceType),
        ("resourceId", e => e.ResourceId),
        ("reason", e => e.Reason),
        ("sourceIp", e => e.SourceIp),
        ("userAgent", e => e.UserAgent),
        ("requestId", e => e.RequestId),
        ("correlationId", e => e.CorrelationId.ToString()),
        ("snapshotBefore", e => e.SnapshotBefore),
        ("snapshotAfter", e => e.SnapshotAfter),
    ];

    // 檔案 = Begin + 各 Page + End。
    public static string Begin(AuditExportFormat format) =>
        format == AuditExportFormat.Csv ? string.Join(',', Columns.Select(c => c.Name)) + "\r\n" : "[";

    public static string Page(AuditExportFormat format, IReadOnlyList<AuditEntry> entries, bool isFirst)
    {
        var page = new StringBuilder();
        foreach (var entry in entries)
        {
            if (format == AuditExportFormat.Csv)
            {
                page.AppendJoin(',', Columns.Select(c => Field(c.Value(entry)))).Append("\r\n");
                continue;
            }

            if (!isFirst || page.Length > 0)
                page.Append(',');
            page.Append(JsonSerializer.Serialize(AuditEntryView.From(entry), JsonSerializerOptions.Web));
        }

        return page.ToString();
    }

    public static string End(AuditExportFormat format) => format == AuditExportFormat.Csv ? string.Empty : "]";

    private static string Field(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        // 試算表會把這些開頭當公式執行（CSV injection）。
        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            value = "'" + value;

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
