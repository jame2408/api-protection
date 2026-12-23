using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.ListScopes;

public interface IListScopesHandler
{
    Task<Result<ListScopesResponse, Failure>> HandleAsync(CancellationToken cancel = default);
}
