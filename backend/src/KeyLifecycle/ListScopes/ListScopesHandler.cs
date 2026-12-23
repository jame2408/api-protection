using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.ListScopes;

public class ListScopesHandler(IScopeRegistry registry) : IListScopesHandler
{
    public async Task<Result<ListScopesResponse, Failure>> HandleAsync(CancellationToken cancel = default)
    {
        var names = await registry.ListNamesAsync(cancel);

        // 資料庫的排序依 collation 而異；對外固定為 ordinal。
        return new ListScopesResponse(names.Order(StringComparer.Ordinal).ToList());
    }
}
