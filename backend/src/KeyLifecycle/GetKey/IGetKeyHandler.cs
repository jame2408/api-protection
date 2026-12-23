using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.GetKey;

public interface IGetKeyHandler
{
    Task<Result<KeyDetailView, Failure>> HandleAsync(GetKeyQuery query, CancellationToken cancel = default);
}
