namespace ApiKeyManagement.TeamAccess.Domain;

public interface ITeamRepository
{
    void Add(Team team);

    /// <summary>Across tenants, for platform operations only. Tracked.</summary>
    Task<Team?> FindAsync(Guid teamId, CancellationToken cancel = default);

    /// <summary>Tracked; null when the tenant has no such team.</summary>
    Task<Team?> GetByIdAsync(Guid teamId, string tenantId, CancellationToken cancel = default);

    Task<bool> ExistsNameAsync(string tenantId, string name, CancellationToken cancel = default);

    Task<Team?> GetByConsumerAsync(string tenantId, string consumerId, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
