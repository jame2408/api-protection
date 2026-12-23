using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class TeamRepository(AppDbContext db) : ITeamRepository
{
    public void Add(Team team) => db.Teams.Add(team);

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);
}
