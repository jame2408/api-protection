using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain;

public enum Severity { Low, Medium, High, Critical }

public enum AlertStatus { Open, Acknowledged, Resolved }

/// <summary>What the rule measured when it fired.</summary>
public sealed record AlertDetails(string Metric, double Threshold, double Actual, TimeSpan Window);

/// <summary>Tenant-scoped alert raised by the detection engine.</summary>
public class SecurityAlert : AggregateRoot<Guid>
{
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

    public Result<SecurityAlert, Failure> Resolve(string actorId, string? resolution, DateTimeOffset now)
    {
        if (Status == AlertStatus.Resolved)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.InvalidStateTransition);

        if (string.IsNullOrWhiteSpace(resolution))
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorResolutionRequired);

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
