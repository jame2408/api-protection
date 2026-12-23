using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.ListKeys;

public interface IListKeysHandler
{
    Task<Result<Page<KeySummaryView>, Failure>> HandleAsync(ListKeysQuery query, CancellationToken cancel = default);
}
