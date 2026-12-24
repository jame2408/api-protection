using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class SecurityEventStatistics(AppDbContext db) : ISecurityEventStatistics
{
    private sealed class Occurrence
    {
        public string Target { get; init; } = string.Empty;
        public string TenantId { get; init; } = string.Empty;
        public long Count { get; init; }
        public DateTimeOffset FirstSeenAt { get; init; }
        public DateTimeOffset LastSeenAt { get; init; }
    }

    public async Task<IReadOnlyList<string>> OffendingTargetsAsync(
        SecurityAlertDefinition definition, DateTimeOffset since, long threshold, int take,
        CancellationToken cancel = default)
    {
        var type = definition.Type;

        return await Matching(definition, since)
            .GroupBy(o => o.Target)
            .Select(g => new { Target = g.Key, Total = g.Sum(o => o.Count) })
            .Where(g => g.Total >= threshold
                && !db.SecurityEventAlerts.Any(
                    a => a.Type == type && a.Target == g.Target && a.Status != AlertStatus.Resolved))
            .OrderByDescending(g => g.Target == string.Empty).ThenByDescending(g => g.Total).ThenBy(g => g.Target)
            .Take(take)
            .Select(g => g.Target)
            .ToListAsync(cancel);
    }

    public async Task<IReadOnlyList<TargetActivity>> ActivityAsync(
        SecurityAlertDefinition definition, IReadOnlyCollection<string> targets, DateTimeOffset from,
        DateTimeOffset boundary, DateTimeOffset windowStart, CancellationToken cancel = default)
    {
        var rows = await Matching(definition, from < windowStart ? from : windowStart)
            .Where(o => targets.Contains(o.Target))
            .GroupBy(o => o.Target)
            .Select(g => new
            {
                Target = g.Key,
                Settled = g.Sum(o => o.FirstSeenAt >= from && o.FirstSeenAt < boundary ? o.Count : 0),
                Recent = g.Sum(o => o.FirstSeenAt >= boundary ? o.Count : 0),
                InWindow = g.Sum(o => o.FirstSeenAt >= windowStart ? o.Count : 0),
                FirstSeenAt = g.Min(o => o.FirstSeenAt),
                LastSeenAt = g.Max(o => o.LastSeenAt),
                // 空字串排在任何值之前，有租戶時取得到。
                TenantId = g.Max(o => o.TenantId),
            })
            .ToListAsync(cancel);

        return rows
            .Select(r => new TargetActivity(
                r.Target, r.Settled, r.Recent, r.InWindow, r.FirstSeenAt, r.LastSeenAt,
                string.IsNullOrEmpty(r.TenantId) ? null : r.TenantId))
            .ToList();
    }

    private IQueryable<Occurrence> Matching(SecurityAlertDefinition definition, DateTimeOffset since)
    {
        var eventType = definition.EventType;
        var reasons = definition.Reasons.ToArray();
        var events = db.SecurityEvents
            .Where(e => e.Type == eventType && e.FirstSeenAt >= since && reasons.Contains(e.Reason));

        return definition.TargetKind switch
        {
            AlertTargetKind.SourceIp => events.Select(e => new Occurrence
            {
                Target = e.SourceIp,
                TenantId = e.TenantId,
                Count = e.Count,
                FirstSeenAt = e.FirstSeenAt,
                LastSeenAt = e.LastSeenAt,
            }),
            AlertTargetKind.Subject => events.Select(e => new Occurrence
            {
                Target = e.Subject,
                TenantId = e.TenantId,
                Count = e.Count,
                FirstSeenAt = e.FirstSeenAt,
                LastSeenAt = e.LastSeenAt,
            }),
            _ => events.Select(e => new Occurrence
            {
                Target = e.KeyId == null ? string.Empty : e.KeyId.Value.ToString(),
                TenantId = e.TenantId,
                Count = e.Count,
                FirstSeenAt = e.FirstSeenAt,
                LastSeenAt = e.LastSeenAt,
            }),
        };
    }
}
