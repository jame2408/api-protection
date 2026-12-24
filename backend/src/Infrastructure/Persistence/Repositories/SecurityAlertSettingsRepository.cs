using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class SecurityAlertSettingsRepository(AppDbContext db) : ISecurityAlertSettingsRepository
{
    public Task<SecurityAlertSettings?> FindAsync(CancellationToken cancel = default)
        => db.SecurityAlertSettings.FirstOrDefaultAsync(cancel);

    public void Add(SecurityAlertSettings settings) => db.SecurityAlertSettings.Add(settings);

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);
}
