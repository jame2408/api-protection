using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Application;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class SecurityAlertRepository(AppDbContext db) : ISecurityAlertRepository, ISecurityAlertReadRepository
{
    public async Task<PageSlice<AlertWithRule>> ListAsync(
        AlertListFilter filter, PageRequest<Guid> page, CancellationToken cancel = default)
    {
        var matching = db.SecurityAlerts.AsNoTracking().Where(a => a.TenantId == filter.TenantId);
        if (filter.Status is { } status)
            matching = matching.Where(a => a.Status == status);
        if (filter.Severity is { } severity)
            matching = matching.Where(a => a.Severity == severity);
        if (filter.KeyId is { } keyId)
            matching = matching.Where(a => a.KeyId == keyId);

        var total = await matching.CountAsync(cancel);
        if (page.After is { } after)
        {
            var at = after.At.ToUniversalTime();
            var id = after.Id;
            matching = matching.Where(a => EF.Functions.LessThan(
                ValueTuple.Create(a.DetectedAt, a.Id), ValueTuple.Create(at, id)));
        }

        // 規則沒有刪除操作，但用 left join 讓警報不會因規則缺漏而消失。
        var items = await (
                from alert in matching
                    .OrderByDescending(a => a.DetectedAt).ThenByDescending(a => a.Id).Take(page.Take)
                join rule in db.DetectionRules on alert.RuleId equals rule.Id into rules
                from rule in rules.DefaultIfEmpty()
                select new AlertWithRule(alert, rule == null ? string.Empty : rule.Name))
            .ToListAsync(cancel);

        // join 不保證順序。
        return new PageSlice<AlertWithRule>(
            items.OrderByDescending(r => r.Alert.DetectedAt).ThenByDescending(r => r.Alert.Id).ToList(), total);
    }

    public Task<SecurityAlert?> GetAsync(Guid alertId, string tenantId, CancellationToken cancel = default)
        => db.SecurityAlerts.FirstOrDefaultAsync(a => a.Id == alertId && a.TenantId == tenantId, cancel);

    public void Add(SecurityAlert alert)
        => db.SecurityAlerts.Add(alert);

    public Task<bool> ExistsSinceAsync(
        Guid ruleId, Guid keyId, DateTimeOffset since, CancellationToken cancel = default)
        => db.SecurityAlerts.AnyAsync(
            a => a.RuleId == ruleId && a.KeyId == keyId && a.DetectedAt > since, cancel);

    public void DiscardChanges() => db.ChangeTracker.Clear();

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);
}
