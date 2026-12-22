using ApiKeyManagement.Audit.Domain;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class AuditEntryRepository(AppDbContext db) : IAuditEntryRepository
{
    public async Task AppendAsync(AuditEntry entry, CancellationToken cancel = default)
    {
        db.AuditEntries.Add(entry);
        await db.SaveChangesAsync(cancel);
    }
}
