namespace ApiKeyManagement.TeamAccess.Domain;

public interface ITeamRepository
{
    void Add(Team team);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
