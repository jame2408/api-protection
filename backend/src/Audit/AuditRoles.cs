namespace ApiKeyManagement.Audit;

internal static class AuditRoles
{
    /// <summary>Who may read the audit trail (api-spec.md §3.5).</summary>
    public static readonly string[] Readers = ["SecurityAdmin", "TenantAdmin", "PlatformAdmin"];

    /// <summary>Who may sign in to the management console and out of it: people, never machines.</summary>
    public static readonly string[] ConsoleUsers = ["PlatformAdmin", "SecurityAdmin", "TenantAdmin", "Consumer"];
}
