using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class SecurityEventAlertRepository(AppDbContext db) : ISecurityEventAlertRepository
{
    public Task<SecurityEventAlert?> GetAsync(Guid alertId, CancellationToken cancel = default)
        => db.SecurityEventAlerts.FirstOrDefaultAsync(a => a.Id == alertId, cancel);

    public void Add(SecurityEventAlert alert) => db.SecurityEventAlerts.Add(alert);

    public async Task<IReadOnlyList<SecurityEventAlert>> ListUnresolvedAsync(
        string type, string? afterTarget, int take, CancellationToken cancel = default)
    {
        var unresolved = Unresolved(type);
        if (afterTarget is not null)
            unresolved = unresolved.Where(a => a.Target.CompareTo(afterTarget) > 0);

        return await unresolved.OrderBy(a => a.Target).Take(take).ToListAsync(cancel);
    }

    public async Task<IReadOnlyDictionary<string, DateTimeOffset>> LatestResolutionsAsync(
        string type, IReadOnlyCollection<string> targets, CancellationToken cancel = default)
        => await db.SecurityEventAlerts
            .Where(a => a.Type == type && targets.Contains(a.Target) && a.ResolvedAt != null)
            .GroupBy(a => a.Target)
            .Select(g => new { Target = g.Key, ResolvedAt = g.Max(a => a.ResolvedAt!.Value) })
            .ToDictionaryAsync(r => r.Target, r => r.ResolvedAt, cancel);

    public async Task<PendingNotifications> PendingNotificationsAsync(
        string type, int take, CancellationToken cancel = default)
    {
        var pending = Unresolved(type).AsNoTracking().Where(a => a.NotificationPending);
        var totals = await pending
            .GroupBy(a => a.Type)
            .Select(g => new { Total = g.Count(), Count = g.Sum(a => a.Count) })
            .FirstOrDefaultAsync(cancel);
        if (totals is null)
            return new PendingNotifications([], 0, 0);

        var busiest = await pending
            .OrderByDescending(a => a.Count).ThenBy(a => a.Target)
            .Take(take)
            .ToListAsync(cancel);

        return new PendingNotifications(busiest, totals.Total, totals.Count);
    }

    public Task<DateTimeOffset?> LastNotifiedAtAsync(string type, CancellationToken cancel = default)
        => db.SecurityEventAlerts.Where(a => a.Type == type).MaxAsync(a => a.LastNotifiedAt, cancel);

    public Task MarkNotifiedAsync(string type, DateTimeOffset now, CancellationToken cancel = default)
        => Unresolved(type)
            .Where(a => a.NotificationPending)
            .ExecuteUpdateAsync(
                set => set.SetProperty(a => a.NotificationPending, false).SetProperty(a => a.LastNotifiedAt, now),
                cancel);

    public void DiscardChanges() => db.ChangeTracker.Clear();

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);

    private IQueryable<SecurityEventAlert> Unresolved(string type)
        => db.SecurityEventAlerts.Where(a => a.Type == type && a.Status != AlertStatus.Resolved);
}
