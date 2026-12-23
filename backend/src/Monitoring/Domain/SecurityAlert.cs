using ApiKeyManagement.Monitoring.Domain.Events;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain;

public enum Severity { Low, Medium, High, Critical }

public enum AlertStatus { Open, Acknowledged, Resolved }

/// <summary>What the rule measured when it fired.</summary>
public sealed record AlertDetails(string Metric, double Threshold, double Actual, TimeSpan Window);

/// <summary>Tenant-scoped alert raised by the detection engine.</summary>
public class SecurityAlert : AggregateRoot<Guid>
{
    public const int MaxResolutionLength = 1000;

    public string TenantId { get; private set; } = string.Empty;

    public Guid RuleId { get; private set; }

    public Guid KeyId { get; private set; }

    public Severity Severity { get; private set; }

    public AlertStatus Status { get; private set; }

    public DateTimeOffset DetectedAt { get; private set; }

    public AlertDetails Details { get; private set; } = null!;

    public string? AcknowledgedBy { get; private set; }

    public DateTimeOffset? AcknowledgedAt { get; private set; }

    public string? ResolvedBy { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public string? Resolution { get; private set; }

    private SecurityAlert() { }

    private SecurityAlert(
        Guid alertId, string tenantId, Guid ruleId, Guid keyId, Severity severity, AlertDetails details,
        DateTimeOffset detectedAt) : base(alertId)
    {
        TenantId = tenantId;
        RuleId = ruleId;
        KeyId = keyId;
        Severity = severity;
        Details = details;
        DetectedAt = detectedAt;
        Status = AlertStatus.Open;
    }

    public static SecurityAlert Raise(
        string tenantId, Guid ruleId, Guid keyId, Severity severity, AlertDetails details,
        DateTimeOffset detectedAt)
        => new(Guid.NewGuid(), tenantId, ruleId, keyId, severity, details, detectedAt);

    /// <summary>Raises an alert for a rule that fired and records the matching domain event.</summary>
    public static SecurityAlert Detect(
        DetectionRule rule, string tenantId, Guid keyId, AlertDetails details, DateTimeOffset now,
        TravelEvidence? travel = null)
    {
        var alert = Raise(tenantId, rule.Id, keyId, SeverityOf(rule.Condition.Metric), details, now);
        alert.AddDomainEvent(travel is null
            ? new AnomalyDetected(
                Guid.NewGuid(), now, alert.Id, keyId, rule.Id, rule.Name, alert.Severity,
                new AnomalyDetails(
                    details.Metric, details.Threshold, details.Actual, RuleWire.Format(details.Window)))
            : new ImpossibleTravelDetected(
                Guid.NewGuid(), now, alert.Id, keyId, rule.Id, alert.Severity, [travel.From, travel.To],
                travel.DistanceKm, RuleWire.Format(travel.TimeDelta)));
        return alert;
    }

    // api-spec 不開放輸入嚴重度，依 integration spec §4.6 由指標推導。
    private static Severity SeverityOf(MetricType metric) => metric switch
    {
        MetricType.GeoDistance => Severity.Critical,
        MetricType.RequestRate => Severity.Medium,
        _ => Severity.High,
    };

    public Result<SecurityAlert, Failure> Resolve(string actorId, string? resolution, DateTimeOffset now)
    {
        if (Status == AlertStatus.Resolved)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.InvalidStateTransition);

        if (string.IsNullOrWhiteSpace(resolution))
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorResolutionRequired);
        if (resolution.Length > InputLimits.MaxTextLength)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorResolutionTooLong);

        if (resolution.Trim().Length > MaxResolutionLength)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorResolutionTooLong);

        Status = AlertStatus.Resolved;
        ResolvedBy = actorId;
        ResolvedAt = now;
        Resolution = resolution.Trim();
        return this;
    }

    public Result<SecurityAlert, Failure> Acknowledge(string actorId, DateTimeOffset now)
    {
        if (Status != AlertStatus.Open)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.InvalidStateTransition);

        Status = AlertStatus.Acknowledged;
        AcknowledgedBy = actorId;
        AcknowledgedAt = now;
        return this;
    }
}
