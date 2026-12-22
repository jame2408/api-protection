namespace ApiKeyManagement.Audit;

internal static class AuditRoles
{
    /// <summary>Who may read the audit trail (api-spec.md §3.5).</summary>
    public static readonly string[] Readers = ["SecurityAdmin", "TenantAdmin", "PlatformAdmin"];
}
