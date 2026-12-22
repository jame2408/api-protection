namespace ApiKeyManagement.Monitoring.Domain;

public interface ILockRequestDeadLetterRepository
{
    void Add(LockRequestDeadLetter deadLetter);

    /// <summary>Unfinished requests last attempted at or before <paramref name="attemptedBefore"/>.</summary>
    Task<IReadOnlyList<LockRequestDeadLetter>> GetDueAsync(
        DateTimeOffset attemptedBefore, CancellationToken cancel = default);

    /// <summary>
    /// Persists an added or retried request, even if a failed lock attempt dropped the tracking.
    /// </summary>
    Task SaveAsync(LockRequestDeadLetter deadLetter, CancellationToken cancel = default);

    Task RemoveAsync(LockRequestDeadLetter deadLetter, CancellationToken cancel = default);
}
