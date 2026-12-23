using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess.Queries;

public record ListAccessGrantsQuery(
    string TenantId,
    Guid? ProviderTeamId,
    Guid? ConsumerTeamId,
    AccessGrantStatus? Status,
    Viewer Viewer,
    int? PageSize,
    string? Cursor);

public interface IAccessGrantQueryHandler
{
    Task<Result<Page<AccessGrantView>, Failure>> ListAsync(
        ListAccessGrantsQuery query, CancellationToken cancel = default);

    Task<Result<AccessGrantView, Failure>> GetAsync(
        string tenantId, Guid grantId, Viewer viewer, CancellationToken cancel = default);
}

public class AccessGrantQueryHandler(IAccessGrantRepository grants, ITeamRepository teams) : IAccessGrantQueryHandler
{
    public async Task<Result<Page<AccessGrantView>, Failure>> ListAsync(
        ListAccessGrantsQuery query, CancellationToken cancel = default)
    {
        var request = PageRequest.Parse<Guid>(query.PageSize, query.Cursor);
        if (request.IsFailure)
            return request.Error;

        var all = await teams.ListAllAsync(query.TenantId, cancel);
        var visible = query.Viewer.SeesAll
            ? null
            : all.Where(query.Viewer.BelongsTo).Select(t => t.Id).ToList();
        var filter = new AccessGrantFilter(
            query.TenantId, query.ProviderTeamId, query.ConsumerTeamId, query.Status, visible);
        var slice = await grants.ListAsync(filter, request.Value, cancel);
        var byId = all.ToDictionary(t => t.Id);

        return request.Value.ToPage(
            slice,
            g => new PageCursor<Guid>(g.CreatedAt, g.Id),
            g => AccessGrantView.From(g, byId[g.ProviderTeamId], byId[g.ConsumerTeamId], query.Viewer.Subject));
    }

    public async Task<Result<AccessGrantView, Failure>> GetAsync(
        string tenantId, Guid grantId, Viewer viewer, CancellationToken cancel = default)
    {
        var grant = await grants.GetByIdAsync(grantId, tenantId, cancel);
        if (grant is null)
            return FailureProvider.CreateFailure(AccessGrantFailureCodes.NotFound);

        var provider = await teams.GetByIdAsync(grant.ProviderTeamId, tenantId, cancel);
        var consumer = await teams.GetByIdAsync(grant.ConsumerTeamId, tenantId, cancel);
        if (provider is null || consumer is null)
            return FailureProvider.CreateFailure(TeamFailureCodes.TeamNotFound);

        if (!viewer.SeesAll && !viewer.BelongsTo(provider) && !viewer.BelongsTo(consumer))
            return FailureProvider.CreateFailure(TeamFailureCodes.Forbidden);

        return AccessGrantView.From(grant, provider, consumer, viewer.Subject);
    }
}
