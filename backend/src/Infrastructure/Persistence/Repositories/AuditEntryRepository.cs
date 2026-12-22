using ApiKeyManagement.Audit.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class AuditEntryRepository(AppDbContext db) : IAuditEntryRepository
{
    public Task<bool> ExistsAsync(Guid eventId, CancellationToken cancel = default)
        => db.AuditEntries.AnyAsync(e => e.EventId == eventId, cancel);

    public async Task<bool> AppendAsync(AuditEntry entry, CancellationToken cancel = default)
    {
        db.AuditEntries.Add(entry);
        try
        {
            await db.SaveChangesAsync(cancel);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // 並行重投：另一個消費者先寫入了。這不是錯誤，不該進重試。
            db.Entry(entry).State = EntityState.Detached;
            return false;
        }

        return true;
    }
}
