namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>A key something has to be said about.</summary>
public record NoticeKey(Guid KeyId, string TenantId, string ConsumerId, string Name, DateTimeOffset ExpiresAt);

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
}
