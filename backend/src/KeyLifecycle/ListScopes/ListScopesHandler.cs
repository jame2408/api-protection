using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.ListScopes;

public class ListScopesHandler(IScopeRegistry registry, ITeamDirectory teams) : IListScopesHandler
{
    public async Task<Result<ListScopesResponse, Failure>> HandleAsync(
        ListScopesQuery query, CancellationToken cancel = default)
    {
        var names = query.SeesAll
            ? await registry.ListNamesAsync(cancel)
            : await registry.ListNamesUnownedOrOwnedByAsync(await OwnTeamIdsAsync(query.TenantId, cancel), cancel);

        // 資料庫的排序依 collation 而異；對外固定為 ordinal。
        var requiring = await registry.ListNamesRequiringSignatureAsync(cancel);

        return new ListScopesResponse(names
            .Order(StringComparer.Ordinal)
            .Select(name => new ScopeView(name, requiring.Contains(name, StringComparer.Ordinal)))
            .ToList());
    }

    private async Task<IReadOnlyList<Guid>> OwnTeamIdsAsync(string? tenantId, CancellationToken cancel)
        => tenantId is null ? [] : await teams.ListTeamIdsAsync(tenantId, cancel);
}
