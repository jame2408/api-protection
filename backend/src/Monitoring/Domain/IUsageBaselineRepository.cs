namespace ApiKeyManagement.Monitoring.Domain;

public interface IUsageBaselineRepository
{
    Task<UsageBaseline?> GetAsync(Guid keyId, CancellationToken cancel = default);
}
