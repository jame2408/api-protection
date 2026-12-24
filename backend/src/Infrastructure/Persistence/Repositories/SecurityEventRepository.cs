using ApiKeyManagement.Audit.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class SecurityEventRepository(AppDbContext db) : ISecurityEventRepository
{
    public async Task<IReadOnlyList<SecurityEventRecord>> SearchAsync(
        SecurityEventFilter filter, AuditCursor? after, int take, CancellationToken cancel = default)
    {
        var query = db.SecurityEvents.AsNoTracking();
        if (filter.Type is { } type)
            query = query.Where(e => e.Type == type);
        if (filter.Subject is { } subject)
            query = query.Where(e => e.Subject == subject);
        if (filter.SourceIp is { } sourceIp)
            query = query.Where(e => e.SourceIp == sourceIp);
        if (filter.TenantId is { } tenantId)
            query = query.Where(e => e.TenantId == tenantId || e.TargetTenantId == tenantId);
        // timestamptz 參數只接受 UTC。
        if (filter.From?.ToUniversalTime() is { } from)
            query = query.Where(e => e.FirstSeenAt >= from);
        if (filter.To?.ToUniversalTime() is { } to)
            query = query.Where(e => e.FirstSeenAt <= to);
        if (after is not null)
        {
            var at = after.OccurredAt.ToUniversalTime();
            var eventId = after.EventId;
            query = query.Where(e => EF.Functions.LessThan(
                ValueTuple.Create(e.FirstSeenAt, e.EventId), ValueTuple.Create(at, eventId)));
        }

        return await query
            .OrderByDescending(e => e.FirstSeenAt)
            .ThenByDescending(e => e.EventId)
            .Take(take)
            .ToListAsync(cancel);
    }
}
