namespace ApiKeyManagement.Monitoring.Domain;

/// <param name="Busiest">The alerts with the highest counts among those waiting.</param>
/// <param name="Total">How many are waiting.</param>
/// <param name="Count">Their occurrences together.</param>
public sealed record PendingNotifications(IReadOnlyList<SecurityEventAlert> Busiest, int Total, long Count);

public interface ISecurityEventAlertRepository
{
    Task<SecurityEventAlert?> GetAsync(Guid alertId, CancellationToken cancel = default);

    void Add(SecurityEventAlert alert);

    /// <summary>Tracked, ordered by target, starting after <paramref name="afterTarget"/>.</summary>
    Task<IReadOnlyList<SecurityEventAlert>> ListUnresolvedAsync(
        string type, string? afterTarget, int take, CancellationToken cancel = default);

    /// <summary>When each of these targets last had an alert resolved; absent if never.</summary>
    Task<IReadOnlyDictionary<string, DateTimeOffset>> LatestResolutionsAsync(
        string type, IReadOnlyCollection<string> targets, CancellationToken cancel = default);

    /// <summary>Unresolved alerts of this type that name a target.</summary>
    Task<int> CountUnresolvedTargetsAsync(string type, CancellationToken cancel = default);

    Task<PendingNotifications> PendingNotificationsAsync(string type, int take, CancellationToken cancel = default);

    Task<DateTimeOffset?> LastNotifiedAtAsync(string type, CancellationToken cancel = default);

    /// <summary>Saved at once.</summary>
    Task MarkNotifiedAsync(string type, DateTimeOffset now, CancellationToken cancel = default);

    /// <summary>Forgets what is tracked, saved or not.</summary>
    void DiscardChanges();

    Task SaveChangesAsync(CancellationToken cancel = default);
}
