using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.GetConsumer;

public class GetConsumerHandler(IConsumerRepository repository) : IGetConsumerHandler
{
    public async Task<Result<ConsumerView, Failure>> HandleAsync(
        string tenantId, string consumerId, CancellationToken cancel = default)
    {
        var consumer = await repository.GetAsync(consumerId, tenantId, cancel);
        if (consumer is null)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.NotFound);

        return ConsumerView.From(consumer);
    }
}
