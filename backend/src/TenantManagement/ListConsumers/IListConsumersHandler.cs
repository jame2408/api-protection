using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.ListConsumers;

public interface IListConsumersHandler
{
    Task<Result<Page<ConsumerView>, Failure>> HandleAsync(
        ListConsumersQuery query, CancellationToken cancel = default);
}
