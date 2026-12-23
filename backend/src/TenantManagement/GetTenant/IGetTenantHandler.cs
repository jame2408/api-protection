using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.GetTenant;

public interface IGetTenantHandler
{
    Task<Result<TenantView, Failure>> HandleAsync(string tenantId, CancellationToken cancel = default);
}
