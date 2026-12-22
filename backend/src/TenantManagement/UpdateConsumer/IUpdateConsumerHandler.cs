using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.UpdateConsumer;

public interface IUpdateConsumerHandler
{
    Task<Result<UpdateConsumerResponse, Failure>> HandleAsync(
        UpdateConsumerCommand command, CancellationToken cancel = default);
}
