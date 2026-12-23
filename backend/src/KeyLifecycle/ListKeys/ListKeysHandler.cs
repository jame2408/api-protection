using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.ListKeys;

public class ListKeysHandler(IApiKeyReadRepository repository) : IListKeysHandler
{
    public async Task<Result<Page<KeySummaryView>, Failure>> HandleAsync(
        ListKeysQuery query, CancellationToken cancel = default)
    {
        var request = PageRequest.Parse<Guid>(query.PageSize, query.Cursor);
        if (request.IsFailure)
            return request.Error;

        var slice = await repository.ListByConsumerAsync(query.Filter, request.Value, cancel);

        return request.Value.ToPage(
            slice, r => new PageCursor<Guid>(r.Key.CreatedAt, r.Key.Id), KeySummaryView.From);
    }
}
