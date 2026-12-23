using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.GetKey;

public class GetKeyHandler(IApiKeyReadRepository repository) : IGetKeyHandler
{
    public async Task<Result<KeyDetailView, Failure>> HandleAsync(
        GetKeyQuery query, CancellationToken cancel = default)
    {
        var row = await repository.GetWithUsageAsync(query.KeyId, query.TenantId, cancel);
        if (row is null)
            return FailureProvider.CreateFailure(GetKeyFailureCodes.KeyNotFound);

        if (query.ActorConsumerId is not null && query.ActorConsumerId != row.Key.ConsumerId)
            return FailureProvider.CreateFailure(GetKeyFailureCodes.Forbidden);

        return KeyDetailView.From(row);
    }
}
