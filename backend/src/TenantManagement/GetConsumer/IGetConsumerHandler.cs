using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.GetConsumer;

public interface IGetConsumerHandler
{
    Task<Result<ConsumerView, Failure>> HandleAsync(
        string tenantId, string consumerId, CancellationToken cancel = default);
}
