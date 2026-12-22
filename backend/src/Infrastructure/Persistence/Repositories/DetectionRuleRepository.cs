using ApiKeyManagement.Monitoring.Domain;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class DetectionRuleRepository(AppDbContext db) : IDetectionRuleRepository
{
    public void Add(DetectionRule rule)
        => db.DetectionRules.Add(rule);

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);
}
