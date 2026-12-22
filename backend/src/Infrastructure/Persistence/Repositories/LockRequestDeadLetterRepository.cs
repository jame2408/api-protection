using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class LockRequestDeadLetterRepository(AppDbContext db) : ILockRequestDeadLetterRepository
{
    public void Add(LockRequestDeadLetter deadLetter)
        => db.LockRequestDeadLetters.Add(deadLetter);

    public async Task<IReadOnlyList<LockRequestDeadLetter>> GetDueAsync(
        DateTimeOffset attemptedBefore, CancellationToken cancel = default)
    {
        var until = attemptedBefore.ToUniversalTime();
        return await db.LockRequestDeadLetters
            .Where(d => d.CompletedAt == null && d.LastAttemptAt <= until)
            .OrderBy(d => d.CreatedAt)
            .ToListAsync(cancel);
    }

    public Task SaveAsync(LockRequestDeadLetter deadLetter, CancellationToken cancel = default)
    {
        if (db.Entry(deadLetter).State == EntityState.Detached)
            db.LockRequestDeadLetters.Update(deadLetter);

        return db.SaveChangesAsync(cancel);
    }

    public Task RemoveAsync(LockRequestDeadLetter deadLetter, CancellationToken cancel = default)
    {
        db.LockRequestDeadLetters.Remove(deadLetter);

        return db.SaveChangesAsync(cancel);
    }
}
