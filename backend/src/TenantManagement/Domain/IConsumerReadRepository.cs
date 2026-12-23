using ApiKeyManagement.SharedKernel.Application;

namespace ApiKeyManagement.TenantManagement.Domain;

public interface IConsumerReadRepository
{
    Task<PageSlice<Consumer>> ListAsync(
        string tenantId, PageRequest<string> page, CancellationToken cancel = default);
}
