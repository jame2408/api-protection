namespace ApiKeyManagement.Monitoring.Domain;

public interface IDetectionRuleRepository
{
    void Add(DetectionRule rule);

    Task<DetectionRule?> GetByIdAsync(Guid ruleId, CancellationToken cancel = default);

    Task<IReadOnlyList<DetectionRule>> GetAllAsync(CancellationToken cancel = default);

    Task<bool> ExistsByNameAsync(string name, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
