using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class PlatformSettingsRepository(AppDbContext db) : IPlatformSettingsRepository, IPlatformSettingsReader
{
    public Task<PlatformSettings?> FindAsync(CancellationToken cancel = default)
        => db.PlatformSettings.FirstOrDefaultAsync(cancel);

    public void Add(PlatformSettings settings) => db.PlatformSettings.Add(settings);

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);

    public async Task<PlatformSettingsSnapshot> ReadAsync(CancellationToken cancel = default)
        => (await db.PlatformSettings.AsNoTracking().FirstOrDefaultAsync(cancel))?.ToSnapshot()
            ?? PlatformSettings.Defaults;
}
