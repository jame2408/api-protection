using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.Contracts;

public class TeamDirectory(ITeamRepository teams) : ITeamDirectory
{
    public async Task<Guid?> FindTeamIdByConsumerAsync(
        string tenantId, string consumerId, CancellationToken cancel = default)
        => (await teams.GetByConsumerAsync(tenantId, consumerId, cancel))?.Id;
}
