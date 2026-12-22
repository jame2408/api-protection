namespace ApiKeyManagement.Monitoring.Domain;

public interface IDetectionRuleRepository
{
    void Add(DetectionRule rule);

    Task<bool> ExistsByNameAsync(string name, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
