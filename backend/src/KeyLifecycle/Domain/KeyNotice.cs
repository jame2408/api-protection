namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>
/// What the holders of a key have already been told, so that they are told once. Deliberately not part
/// of <see cref="ApiKey"/>: validation reads that row, and writing to it would change its concurrency token.
/// </summary>
public class KeyNotice
{
    public Guid KeyId { get; private set; }

    /// <summary>The smallest "days before expiry" already announced.</summary>
    public int? ExpiryNoticeDays { get; private set; }

    /// <summary>When the key was last announced as unused; older than its last use, it no longer counts.</summary>
    public DateTimeOffset? UnusedNotifiedAt { get; private set; }

    /// <summary>When the key was last restored: it has not been idle any longer than since then.</summary>
    public DateTimeOffset? IdleSince { get; private set; }

    // EF Core
    private KeyNotice() { }
}
