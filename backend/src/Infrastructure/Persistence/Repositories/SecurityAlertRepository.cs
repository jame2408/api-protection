using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class SecurityAlertRepository(AppDbContext db) : ISecurityAlertRepository
{
    public Task<SecurityAlert?> GetAsync(Guid alertId, string tenantId, CancellationToken cancel = default)
        => db.SecurityAlerts.FirstOrDefaultAsync(a => a.Id == alertId && a.TenantId == tenantId, cancel);

    public void Add(SecurityAlert alert)
        => db.SecurityAlerts.Add(alert);

    public Task<bool> ExistsSinceAsync(
        Guid ruleId, Guid keyId, DateTimeOffset since, CancellationToken cancel = default)
        => db.SecurityAlerts.AnyAsync(
            a => a.RuleId == ruleId && a.KeyId == keyId && a.DetectedAt > since, cancel);

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);
}
