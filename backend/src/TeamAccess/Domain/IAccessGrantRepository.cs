namespace ApiKeyManagement.TeamAccess.Domain;

public interface IAccessGrantRepository
{
    void Add(AccessGrant grant);

    /// <summary>Tracked; null when the tenant has no such grant.</summary>
    Task<AccessGrant?> GetByIdAsync(Guid grantId, string tenantId, CancellationToken cancel = default);

    /// <summary>Whether the pair already has a Requested or Active grant (INV-6).</summary>
    Task<bool> ExistsOpenAsync(Guid providerTeamId, Guid consumerTeamId, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
