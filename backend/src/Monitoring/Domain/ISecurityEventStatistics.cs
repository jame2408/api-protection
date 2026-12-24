namespace ApiKeyManagement.Monitoring.Domain;

/// <param name="Target">Empty when the events do not say.</param>
/// <param name="Settled">Occurrences from <c>from</c> up to <c>boundary</c>.</param>
/// <param name="Recent">Occurrences from <c>boundary</c> on.</param>
/// <param name="InWindow">Occurrences from <c>windowStart</c> on.</param>
public sealed record TargetActivity(
    string Target,
    long Settled,
    long Recent,
    long InWindow,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset LastSeenAt,
    string? TenantId);

/// <summary>
/// Aggregates of the security event log. The log belongs to Audit; this is the only way Monitoring
/// looks at it, and it never loads the events themselves. Events are counted by the minute their row
/// started in. A row last seen no later than the latest resolution of an alert of this type about its
/// target is left out: that alert already dealt with it.
/// </summary>
public interface ISecurityEventStatistics
{
    /// <summary>
    /// Targets with at least <paramref name="threshold"/> occurrences since <paramref name="since"/> and
    /// no unresolved alert of this type, busiest first; the empty target, if it qualifies, comes before all.
    /// </summary>
    Task<IReadOnlyList<TargetActivity>> OffendingAsync(
        SecurityAlertDefinition definition, DateTimeOffset since, DateTimeOffset boundary, long threshold, int take,
        CancellationToken cancel = default);

    /// <summary>
    /// What these targets did. Those with no event since the earlier of <paramref name="from"/> and
    /// <paramref name="windowStart"/> are left out.
    /// </summary>
    Task<IReadOnlyList<TargetActivity>> ActivityAsync(
        SecurityAlertDefinition definition, IReadOnlyCollection<string> targets, DateTimeOffset from,
        DateTimeOffset boundary, DateTimeOffset windowStart, CancellationToken cancel = default);
}
