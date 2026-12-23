using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.SearchKeys;

public interface ISearchKeysHandler
{
    Task<Result<Page<TenantKeySummaryView>, Failure>> HandleAsync(
        SearchKeysQuery query, CancellationToken cancel = default);
}
