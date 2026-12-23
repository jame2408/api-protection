using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.ListKeys;

public class ListKeysHandler(IApiKeyReadRepository repository) : IListKeysHandler
{
    public async Task<Result<Page<KeySummaryView>, Failure>> HandleAsync(
        ListKeysQuery query, CancellationToken cancel = default)
    {
        var rows = await repository.ListByConsumerAsync(query.Filter, cancel);

        return new Page<KeySummaryView>(rows.Select(KeySummaryView.From).ToList(), null, rows.Count);
    }
}
