using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class TeamRepository(AppDbContext db) : ITeamRepository
{
    public void Add(Team team) => db.Teams.Add(team);

    public Task<Team?> GetByConsumerAsync(string tenantId, string consumerId, CancellationToken cancel = default)
        => db.Teams.FirstOrDefaultAsync(t => t.TenantId == tenantId && t.ConsumerId == consumerId, cancel);

    public Task<bool> ExistsNameAsync(string tenantId, string name, CancellationToken cancel = default)
        => db.Teams.AnyAsync(t => t.TenantId == tenantId && t.Name == name, cancel);

    public Task<Team?> GetByIdAsync(Guid teamId, string tenantId, CancellationToken cancel = default)
        => db.Teams.FirstOrDefaultAsync(t => t.Id == teamId && t.TenantId == tenantId, cancel);

    public Task<Team?> FindAsync(Guid teamId, CancellationToken cancel = default)
        => db.Teams.FirstOrDefaultAsync(t => t.Id == teamId, cancel);

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);
}
