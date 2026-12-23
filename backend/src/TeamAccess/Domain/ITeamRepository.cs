namespace ApiKeyManagement.TeamAccess.Domain;

public interface ITeamRepository
{
    void Add(Team team);

    Task<bool> ExistsNameAsync(string tenantId, string name, CancellationToken cancel = default);

    Task<Team?> GetByConsumerAsync(string tenantId, string consumerId, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
