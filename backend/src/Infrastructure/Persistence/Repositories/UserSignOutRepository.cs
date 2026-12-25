using ApiKeyManagement.Audit.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class UserSignOutRepository(AppDbContext db) : IUserSignOutRepository
{
    public async Task<T> InSubjectScopeAsync<T>(
        string subject, Func<Task<T>> action, CancellationToken cancel = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        var scope = "user-sign-out:" + subject;
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({scope}, 0))", cancel);

        var result = await action();
        await transaction.CommitAsync(cancel);

        return result;
    }

    public Task<UserSignOut?> FindAsync(string subject, CancellationToken cancel = default)
        => db.UserSignOuts.FirstOrDefaultAsync(u => u.Id == subject, cancel);

    public void Add(UserSignOut signOut) => db.UserSignOuts.Add(signOut);

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);
}
