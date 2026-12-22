using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class DetectionRuleRepository(AppDbContext db) : IDetectionRuleRepository
{
    public void Add(DetectionRule rule)
        => db.DetectionRules.Add(rule);

    public Task<DetectionRule?> GetByIdAsync(Guid ruleId, CancellationToken cancel = default)
        => db.DetectionRules.FirstOrDefaultAsync(r => r.Id == ruleId, cancel);

    public async Task<IReadOnlyList<DetectionRule>> GetAllAsync(CancellationToken cancel = default)
        => await db.DetectionRules.AsNoTracking().ToListAsync(cancel);

    public Task<bool> ExistsByNameAsync(string name, CancellationToken cancel = default)
        => db.DetectionRules.AnyAsync(r => r.Name == name, cancel);

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);
}
