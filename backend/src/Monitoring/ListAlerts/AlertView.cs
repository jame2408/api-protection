using ApiKeyManagement.Monitoring.Domain;

namespace ApiKeyManagement.Monitoring.ListAlerts;

/// <summary>api-spec.md §3.4.5.</summary>
public record AlertView(
    Guid AlertId,
    string TenantId,
    Guid RuleId,
    string RuleName,
    Guid KeyId,
    Severity Severity,
    AlertStatus Status,
    DateTimeOffset DetectedAt,
    AlertDetailsView Details)
{
    public static AlertView From(AlertWithRule row)
    {
        var alert = row.Alert;

        return new AlertView(
            alert.Id, alert.TenantId, alert.RuleId, row.RuleName, alert.KeyId, alert.Severity, alert.Status,
            alert.DetectedAt,
            new AlertDetailsView(
                alert.Details.Metric, alert.Details.Threshold, alert.Details.Actual,
                RuleWire.Format(alert.Details.Window)));
    }
}

public record AlertDetailsView(
    [property: RuleMetricValues] string Metric, double Threshold, double Actual, string Window);
