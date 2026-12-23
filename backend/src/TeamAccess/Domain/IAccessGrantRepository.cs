namespace ApiKeyManagement.TeamAccess.Domain;

public interface IAccessGrantRepository
{
    void Add(AccessGrant grant);

    /// <summary>Whether the pair already has a Requested or Active grant (INV-6).</summary>
    Task<bool> ExistsOpenAsync(Guid providerTeamId, Guid consumerTeamId, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
