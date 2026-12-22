using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.RegisterConsumer;

public interface IRegisterConsumerHandler
{
    Task<Result<RegisterConsumerResponse, Failure>> HandleAsync(
        RegisterConsumerCommand command, CancellationToken cancel = default);
}
