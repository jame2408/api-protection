namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>A key something has to be said about.</summary>
public record NoticeKey(
    Guid KeyId, string TenantId, string ConsumerId, string Name, DateTimeOffset ExpiresAt,
    DateTimeOffset? LastUsedAt = null);

/// <remarks>
/// A key is unused when it is active, its tenant is not suspended, and neither its last use (or, never
/// used, its creation) nor its last restoration is later than <c>idleBefore</c>.
/// </remarks>
public interface IKeyNoticeRepository
{
    /// <summary>
    /// Unfinished keys without a successor that expire within <paramref name="noticeDays"/> and have not
    /// been announced for that period yet, or within <paramref name="finalDays"/> and only for a longer one.
    /// Soonest first.
    /// </summary>
    Task<IReadOnlyList<NoticeKey>> ListExpiringAsync(
        DateTimeOffset now, int noticeDays, int? finalDays, int take, CancellationToken cancel = default);

    Task MarkExpiryNotifiedAsync(
        IReadOnlyCollection<Guid> keyIds, int noticeDays, CancellationToken cancel = default);

    /// <summary>
    /// Unused keys not yet announced in their current idle period, or, when the message is to warn of a
    /// suspension, not yet warned of it.
    /// </summary>
    Task<IReadOnlyList<NoticeKey>> ListUnusedToAnnounceAsync(
        DateTimeOffset idleBefore, bool warningOfSuspension, int take, CancellationToken cancel = default);

    Task MarkUnusedNotifiedAsync(
        IReadOnlyCollection<Guid> keyIds, DateTimeOffset at, bool warnedOfSuspension,
        CancellationToken cancel = default);

    /// <summary>Unused keys warned, in their current idle period, no later than <paramref name="warnedBefore"/>.</summary>
    Task<IReadOnlyList<NoticeKey>> ListUnusedToSuspendAsync(
        DateTimeOffset idleBefore, DateTimeOffset warnedBefore, int take, CancellationToken cancel = default);

    /// <summary>Whether any key at all has been recorded as used since then.</summary>
    Task<bool> AnyUsageSinceAsync(DateTimeOffset since, CancellationToken cancel = default);

    /// <returns>Tracked, so that a change to it is saved together with the key's.</returns>
    Task<KeyNotice?> FindAsync(Guid keyId, CancellationToken cancel = default);

    /// <summary>Keys still suspended as unused whose tenant has not been told.</summary>
    Task<IReadOnlyList<NoticeKey>> ListUnannouncedSuspensionsAsync(int take, CancellationToken cancel = default);

    Task MarkSuspensionsAnnouncedAsync(IReadOnlyCollection<Guid> keyIds, CancellationToken cancel = default);

    Task<KeyNoticeScanState?> FindScanStateAsync(CancellationToken cancel = default);

    void Add(KeyNoticeScanState state);

    Task SaveChangesAsync(CancellationToken cancel = default);

    /// <summary>Takes effect at once, whether or not anything else is saved afterwards.</summary>
    Task RestartIdlePeriodAsync(Guid keyId, DateTimeOffset now, CancellationToken cancel = default);
}
