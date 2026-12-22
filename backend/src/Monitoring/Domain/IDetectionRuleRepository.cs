namespace ApiKeyManagement.Monitoring.Domain;

public interface IDetectionRuleRepository
{
    void Add(DetectionRule rule);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
