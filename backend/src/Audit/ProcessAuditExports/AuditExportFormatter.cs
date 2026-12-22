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

    public static string Format(AuditExportFormat format, IReadOnlyList<AuditEntry> entries) =>
        format == AuditExportFormat.Csv
            ? Csv(entries)
            : JsonSerializer.Serialize(entries.Select(AuditEntryView.From), JsonSerializerOptions.Web);

    private static string Csv(IReadOnlyList<AuditEntry> entries)
    {
        var csv = new StringBuilder();
        csv.AppendJoin(',', Columns.Select(c => c.Name)).Append("\r\n");
        foreach (var entry in entries)
            csv.AppendJoin(',', Columns.Select(c => Field(c.Value(entry)))).Append("\r\n");

        return csv.ToString();
    }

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
