using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.Contracts;

public class TeamDirectory(ITeamRepository teams) : ITeamDirectory
{
    public async Task<IReadOnlyList<Guid>> ListTeamIdsAsync(string tenantId, CancellationToken cancel = default)
        => (await teams.ListAllAsync(tenantId, cancel)).Select(t => t.Id).ToList();

    public async Task<Guid?> FindTeamIdByConsumerAsync(
        string tenantId, string consumerId, CancellationToken cancel = default)
        => (await teams.GetByConsumerAsync(tenantId, consumerId, cancel))?.Id;
}
