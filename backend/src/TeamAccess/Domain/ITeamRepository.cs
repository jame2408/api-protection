namespace ApiKeyManagement.TeamAccess.Domain;

public interface ITeamRepository
{
    void Add(Team team);

    Task<Team?> GetByConsumerAsync(string tenantId, string consumerId, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
