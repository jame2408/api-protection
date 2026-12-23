using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence;

/// <summary>The one advisory lock that key issuance and grant revocation share.</summary>
internal static class GrantLock
{
    public static Task AcquireAsync(AppDbContext db, Guid grantId, CancellationToken cancel)
    {
        var scope = $"access-grant:{grantId}";

        return db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({scope}, 0))", cancel);
    }
}
