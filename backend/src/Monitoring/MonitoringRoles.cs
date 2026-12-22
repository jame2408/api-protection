namespace ApiKeyManagement.Monitoring;

internal static class MonitoringRoles
{
    /// <summary>Who may configure rules and handle alerts (api-spec.md §3.4).</summary>
    public static readonly string[] Administrators = ["SecurityAdmin", "PlatformAdmin"];
}
