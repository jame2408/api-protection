using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.Queries;

public record TeamScopesResponse(IReadOnlyList<TeamScope> Data);

public interface ITeamQueryHandler
{
    Task<Result<Page<TeamView>, Failure>> ListAsync(
        string tenantId, Viewer viewer, int? pageSize, string? cursor, CancellationToken cancel = default);

    Task<Result<TeamView, Failure>> GetAsync(
        string tenantId, Guid teamId, Viewer viewer, CancellationToken cancel = default);

    Task<Result<TeamScopesResponse, Failure>> ListScopesAsync(
        string tenantId, Guid teamId, CancellationToken cancel = default);
}

public class TeamQueryHandler(ITeamRepository teams, IScopeCatalog scopes) : ITeamQueryHandler
{
    public async Task<Result<Page<TeamView>, Failure>> ListAsync(
        string tenantId, Viewer viewer, int? pageSize, string? cursor, CancellationToken cancel = default)
    {
        var request = PageRequest.Parse<Guid>(pageSize, cursor);
        if (request.IsFailure)
            return request.Error;

        var slice = await teams.ListAsync(tenantId, request.Value, cancel);

        return request.Value.ToPage(
            slice, t => new PageCursor<Guid>(t.CreatedAt, t.Id), t => TeamView.For(t, viewer));
    }

    public async Task<Result<TeamView, Failure>> GetAsync(
        string tenantId, Guid teamId, Viewer viewer, CancellationToken cancel = default)
    {
        var team = await teams.GetByIdAsync(teamId, tenantId, cancel);
        if (team is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        return TeamView.For(team, viewer);
    }

    public async Task<Result<TeamScopesResponse, Failure>> ListScopesAsync(
        string tenantId, Guid teamId, CancellationToken cancel = default)
    {
        var team = await teams.GetByIdAsync(teamId, tenantId, cancel);
        if (team is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        return new TeamScopesResponse(await scopes.ListRegisteredByAsync(team.Id, cancel));
    }
}
