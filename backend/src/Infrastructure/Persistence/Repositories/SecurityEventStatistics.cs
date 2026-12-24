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

    private sealed class Summary
    {
        public string Target { get; init; } = string.Empty;
        public long Settled { get; init; }
        public long Recent { get; init; }
        public long InWindow { get; init; }
        public DateTimeOffset FirstSeenAt { get; init; }
        public DateTimeOffset LastSeenAt { get; init; }
        public string? TenantId { get; init; }
    }

    public async Task<IReadOnlyList<TargetActivity>> OffendingAsync(
        SecurityAlertDefinition definition, DateTimeOffset since, DateTimeOffset boundary, long threshold, int take,
        CancellationToken cancel = default)
    {
        var type = definition.Type;
        var unalerted = Matching(definition, since)
            .Where(o => !db.SecurityEventAlerts.Any(
                a => a.Type == type && a.Target == o.Target && a.Status != AlertStatus.Resolved));

        return Views(await Summarize(unalerted, since, boundary, since)
            .Where(s => s.InWindow >= threshold)
            .OrderByDescending(s => s.Target == string.Empty).ThenByDescending(s => s.InWindow).ThenBy(s => s.Target)
            .Take(take)
            .ToListAsync(cancel));
    }

    public async Task<IReadOnlyList<TargetActivity>> ActivityAsync(
        SecurityAlertDefinition definition, IReadOnlyCollection<string> targets, DateTimeOffset from,
        DateTimeOffset boundary, DateTimeOffset windowStart, CancellationToken cancel = default)
    {
        var matching = Matching(definition, from < windowStart ? from : windowStart)
            .Where(o => targets.Contains(o.Target));

        return Views(await Summarize(matching, from, boundary, windowStart).ToListAsync(cancel));
    }

    private static IQueryable<Summary> Summarize(
        IQueryable<Occurrence> occurrences, DateTimeOffset from, DateTimeOffset boundary, DateTimeOffset windowStart)
        => occurrences
            .GroupBy(o => o.Target)
            .Select(g => new Summary
            {
                Target = g.Key,
                Settled = g.Sum(o => o.FirstSeenAt >= from && o.FirstSeenAt < boundary ? o.Count : 0),
                Recent = g.Sum(o => o.FirstSeenAt >= boundary ? o.Count : 0),
                InWindow = g.Sum(o => o.FirstSeenAt >= windowStart ? o.Count : 0),
                FirstSeenAt = g.Min(o => o.FirstSeenAt),
                LastSeenAt = g.Max(o => o.LastSeenAt),
                // 空字串排在任何值之前，有租戶時取得到。
                TenantId = g.Max(o => o.TenantId),
            });

    private static List<TargetActivity> Views(List<Summary> summaries)
        => summaries.ConvertAll(s => new TargetActivity(
            s.Target, s.Settled, s.Recent, s.InWindow, s.FirstSeenAt, s.LastSeenAt,
            string.IsNullOrEmpty(s.TenantId) ? null : s.TenantId));

    private IQueryable<Occurrence> Matching(SecurityAlertDefinition definition, DateTimeOffset since)
    {
        var eventType = definition.EventType;
        var reasons = definition.Reasons.ToArray();
        var type = definition.Type;
        var events = db.SecurityEvents
            .Where(e => e.Type == eventType && e.FirstSeenAt >= since && reasons.Contains(e.Reason));

        var occurrences = definition.TargetKind switch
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

        return occurrences.Where(o => !db.SecurityEventAlerts.Any(
            a => a.Type == type && a.Target == o.Target && a.ResolvedAt >= o.LastSeenAt));
    }
}
