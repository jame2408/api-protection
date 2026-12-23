using ApiKeyManagement.SharedKernel.Application;

namespace ApiKeyManagement.TenantManagement.Domain;

/// <summary>Untracked reads for the query endpoints.</summary>
public interface ITenantReadRepository
{
    Task<PageSlice<Tenant>> ListAsync(PageRequest<string> page, CancellationToken cancel = default);
}
