using System.ComponentModel;
using ApiKeyManagement.Monitoring.Domain;

namespace ApiKeyManagement.Monitoring.ListSecurityAlerts;

/// <summary>api-spec.md §3.9.</summary>
public record SecurityAlertView(
    Guid AlertId,
    [property: SecurityAlertTypeValues]
    string Type,
    Severity Severity,
    AlertStatus Status,
    AlertTargetKind TargetKind,
    [property: Description("分組的對象：來源位址、使用者或金鑰，依 targetKind；沒有對象時為 null")]
    string? Target,
    string? TenantId,
    [property: Description("告警開始以來的累計次數")]
    long Count,
    int Threshold,
    int WindowMinutes,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset RaisedAt,
    DateTimeOffset? LastNotifiedAt,
    string? AcknowledgedBy,
    DateTimeOffset? AcknowledgedAt,
    string? ResolvedBy,
    DateTimeOffset? ResolvedAt,
    string? Resolution)
{
    public static SecurityAlertView From(SecurityEventAlert alert)
    {
        var definition = SecurityAlertDefinition.Find(alert.Type)!;

        return new SecurityAlertView(
            alert.Id, alert.Type, definition.Severity, alert.Status, definition.TargetKind,
            alert.Target.Length == 0 ? null : alert.Target, alert.TenantId, alert.Count, alert.Threshold,
            alert.WindowMinutes, alert.FirstSeenAt, alert.LastSeenAt, alert.RaisedAt, alert.LastNotifiedAt,
            alert.AcknowledgedBy, alert.AcknowledgedAt, alert.ResolvedBy, alert.ResolvedAt, alert.Resolution);
    }
}
