namespace ApiKeyManagement.Monitoring.Domain;

public interface ISecurityAlertRepository
{
    /// <summary>Scoped by tenant: another tenant's alert is indistinguishable from a missing one.</summary>
    Task<SecurityAlert?> GetAsync(Guid alertId, string tenantId, CancellationToken cancel = default);

    void Add(SecurityAlert alert);

    /// <summary>Whether this rule raised an alert for this key after <paramref name="since"/>.</summary>
    Task<bool> ExistsSinceAsync(Guid ruleId, Guid keyId, DateTimeOffset since, CancellationToken cancel = default);

    /// <summary>Forgets what has not been saved, after a failure left it half done.</summary>
    void DiscardChanges();

    Task SaveChangesAsync(CancellationToken cancel = default);
}
