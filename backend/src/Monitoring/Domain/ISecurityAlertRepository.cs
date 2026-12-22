namespace ApiKeyManagement.Monitoring.Domain;

public interface ISecurityAlertRepository
{
    /// <summary>Scoped by tenant: another tenant's alert is indistinguishable from a missing one.</summary>
    Task<SecurityAlert?> GetAsync(Guid alertId, string tenantId, CancellationToken cancel = default);

    void Add(SecurityAlert alert);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
