using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.SearchKeys;

public class SearchKeysHandler(IApiKeyReadRepository repository) : ISearchKeysHandler
{
    public async Task<Result<Page<TenantKeySummaryView>, Failure>> HandleAsync(
        SearchKeysQuery query, CancellationToken cancel = default)
    {
        var request = PageRequest.Parse<Guid>(query.PageSize, query.Cursor);
        if (request.IsFailure)
            return request.Error;

        var slice = await repository.ListAsync(query.Filter, request.Value, cancel);

        return request.Value.ToPage(
            slice, r => new PageCursor<Guid>(r.Key.CreatedAt, r.Key.Id), TenantKeySummaryView.From);
    }
}
