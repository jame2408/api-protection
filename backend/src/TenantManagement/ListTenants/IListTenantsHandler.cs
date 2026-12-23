using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.ListTenants;

public interface IListTenantsHandler
{
    Task<Result<Page<TenantView>, Failure>> HandleAsync(ListTenantsQuery query, CancellationToken cancel = default);
}
