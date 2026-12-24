using ApiKeyManagement.Monitoring.Domain.Events;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>
/// A platform-wide alert about repeated security events from one target. At most one per type and
/// target is unresolved.
/// </summary>
public class SecurityEventAlert : AggregateRoot<Guid>
{
    /// <summary>An unresolved alert with no event for this long is closed by the system.</summary>
    public static TimeSpan IdleLimit { get; } = TimeSpan.FromDays(7);

    public const string SystemResolver = "system";
    public const string IdleResolution = "7 天沒有再發生，系統自動結案";

    public string Type { get; private set; } = string.Empty;

    /// <summary>Empty when the sources are too spread out or unknown.</summary>
    public string Target { get; private set; } = string.Empty;

    public string? TenantId { get; private set; }

    public AlertStatus Status { get; private set; }

    /// <summary>Occurrences since the alert began.</summary>
    public long Count { get; private set; }

    /// <summary>The part of <see cref="Count"/> from before <see cref="CountedThrough"/>.</summary>
    public long SettledCount { get; private set; }

    /// <summary>Events before this instant are settled and never read again.</summary>
    public DateTimeOffset CountedThrough { get; private set; }

    public int Threshold { get; private set; }

    public int WindowMinutes { get; private set; }

    public DateTimeOffset FirstSeenAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    public DateTimeOffset RaisedAt { get; private set; }

    public DateTimeOffset? LastNotifiedAt { get; private set; }

    public bool NotificationPending { get; private set; }

    public string? AcknowledgedBy { get; private set; }

    public DateTimeOffset? AcknowledgedAt { get; private set; }

    public string? ResolvedBy { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public string? Resolution { get; private set; }

    private SecurityEventAlert() { }

    private SecurityEventAlert(Guid id) : base(id) { }

    /// <param name="activity">What the target did since the alert's count begins.</param>
    /// <param name="boundary">Up to where <see cref="TargetActivity.Settled"/> reaches.</param>
    public static SecurityEventAlert Raise(
        SecurityAlertRule rule, TargetActivity activity, DateTimeOffset boundary, DateTimeOffset now)
    {
        var alert = new SecurityEventAlert(Guid.NewGuid())
        {
            Type = rule.Type,
            Target = activity.Target,
            Status = AlertStatus.Open,
            Threshold = rule.Threshold,
            WindowMinutes = rule.WindowMinutes,
            FirstSeenAt = activity.FirstSeenAt,
            LastSeenAt = activity.LastSeenAt,
            RaisedAt = now,
            NotificationPending = true,
        };
        alert.Absorb(activity, boundary);
        return alert;
    }

    /// <param name="activity">What the target did since <see cref="CountedThrough"/>.</param>
    /// <param name="boundary">Not before <see cref="CountedThrough"/>.</param>
    public void Absorb(TargetActivity activity, DateTimeOffset boundary)
    {
        SettledCount += activity.Settled;
        CountedThrough = boundary;
        Count = SettledCount + activity.Recent;
        SeenAt(activity.LastSeenAt);
        // 來源 IP 可能跨多個租戶；只有針對金鑰或身分的告警指向得出租戶。
        TenantId = SecurityAlertDefinition.Find(Type)?.TargetKind == AlertTargetKind.SourceIp
            ? null
            : activity.TenantId ?? TenantId;
    }

    /// <summary>The attack went on, whether or not it adds to <see cref="Count"/>.</summary>
    public void SeenAt(DateTimeOffset at)
    {
        if (at > LastSeenAt)
            LastSeenAt = at;
    }

    /// <summary>Asks for another notification about an attack that goes on after the cooldown.</summary>
    public void RemindIfDue(TimeSpan cooldown, DateTimeOffset now)
    {
        if (Status == AlertStatus.Open && LastNotifiedAt is { } notified
            && now - notified >= cooldown && LastSeenAt > notified)
        {
            NotificationPending = true;
        }
    }

    public Result<SecurityEventAlert, Failure> Acknowledge(string actorId, DateTimeOffset now)
    {
        if (Status != AlertStatus.Open)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.InvalidStateTransition);

        AddDomainEvent(new SecurityEventAlertAcknowledged(
            Guid.NewGuid(), now, SecurityAlertSettings.PlatformId, Type, Target));
        Status = AlertStatus.Acknowledged;
        AcknowledgedBy = actorId;
        AcknowledgedAt = now;
        NotificationPending = false;
        return this;
    }

    public Result<SecurityEventAlert, Failure> Resolve(string actorId, string? resolution, DateTimeOffset now)
    {
        if (Status == AlertStatus.Resolved)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.InvalidStateTransition);

        if (string.IsNullOrWhiteSpace(resolution))
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorResolutionRequired);

        if (resolution.Trim().Length > InputLimits.MaxTextLength)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorResolutionTooLong);

        AddDomainEvent(new SecurityEventAlertResolved(
            Guid.NewGuid(), now, SecurityAlertSettings.PlatformId, Type, Target, Status.ToString(),
            resolution.Trim()));
        Status = AlertStatus.Resolved;
        ResolvedBy = actorId;
        ResolvedAt = now;
        Resolution = resolution.Trim();
        NotificationPending = false;
        return this;
    }
}
