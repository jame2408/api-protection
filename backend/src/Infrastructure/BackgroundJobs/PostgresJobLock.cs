using ApiKeyManagement.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Keeps one job from running on two instances at once.</summary>
public interface IJobLock
{
    /// <returns>Dispose to release; null when another holder has the job.</returns>
    Task<IAsyncDisposable?> TryAcquireAsync(string job, CancellationToken cancel = default);
}

/// <summary>
/// Transaction-level advisory lock on this scope's own connection: released with the transaction,
/// so a crashed instance cannot leave it behind. The job itself runs in another scope.
/// </summary>
public sealed class PostgresJobLock(AppDbContext db) : IJobLock
{
    public async Task<IAsyncDisposable?> TryAcquireAsync(string job, CancellationToken cancel = default)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancel);
        var key = "job:" + job;
        var acquired = await db.Database
            .SqlQuery<bool>($"""SELECT pg_try_advisory_xact_lock(hashtextextended({key}, 0)) AS "Value" """)
            .SingleAsync(cancel);
        if (acquired)
            return transaction;

        await transaction.DisposeAsync();

        return null;
    }
}
