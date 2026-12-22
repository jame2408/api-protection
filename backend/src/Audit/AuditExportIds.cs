namespace ApiKeyManagement.Audit;

/// <summary>Wire form of an export id (api-spec.md §3.5.2) and where its result is served.</summary>
internal static class AuditExportIds
{
    private const string Prefix = "exp-";

    // 預估值；實際由背景工作的輪詢間隔與資料量決定。
    public static readonly TimeSpan EstimatedDuration = TimeSpan.FromMinutes(1);

    public static string Format(Guid id) => Prefix + id.ToString();

    public static Guid? Parse(string value) =>
        value.StartsWith(Prefix, StringComparison.Ordinal) && Guid.TryParse(value[Prefix.Length..], out var id)
            ? id
            : null;

    public static string DownloadPath(string tenantId, Guid id) =>
        $"/api/v1/tenants/{tenantId}/audit-logs/exports/{Format(id)}";
}
