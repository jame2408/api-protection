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

    /// <summary>Tracked; null when this target has no unresolved alert of this type.</summary>
    Task<SecurityEventAlert?> FindUnresolvedAsync(string type, string target, CancellationToken cancel = default);

    /// <summary>When an alert about this target was last resolved; null if never.</summary>
    Task<DateTimeOffset?> LastResolvedAtAsync(string type, string target, CancellationToken cancel = default);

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
