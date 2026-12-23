using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Application;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class DetectionRuleRepository(AppDbContext db) : IDetectionRuleRepository, IDetectionRuleReadRepository
{
    public async Task<PageSlice<DetectionRule>> ListAsync(
        bool? isActive, PageRequest<Guid> page, CancellationToken cancel = default)
    {
        var matching = db.DetectionRules.AsNoTracking();
        if (isActive is { } active)
            matching = matching.Where(r => r.IsActive == active);

        var total = await matching.CountAsync(cancel);
        if (page.After is { } after)
        {
            var at = after.At.ToUniversalTime();
            var id = after.Id;
            matching = matching.Where(r => EF.Functions.LessThan(
                ValueTuple.Create(r.CreatedAt, r.Id), ValueTuple.Create(at, id)));
        }

        var items = await matching
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Take(page.Take)
            .ToListAsync(cancel);

        return new PageSlice<DetectionRule>(items, total);
    }

    public void Add(DetectionRule rule)
        => db.DetectionRules.Add(rule);

    public Task<DetectionRule?> GetByIdAsync(Guid ruleId, CancellationToken cancel = default)
        => db.DetectionRules.FirstOrDefaultAsync(r => r.Id == ruleId, cancel);

    public async Task<IReadOnlyList<DetectionRule>> GetActiveAsync(CancellationToken cancel = default)
        => await db.DetectionRules.AsNoTracking().Where(r => r.IsActive).ToListAsync(cancel);

    public Task<bool> ExistsByNameAsync(string name, CancellationToken cancel = default)
        => db.DetectionRules.AnyAsync(r => r.Name == name, cancel);

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);
}
