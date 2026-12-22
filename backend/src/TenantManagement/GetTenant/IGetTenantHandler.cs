using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.GetTenant;

public interface IGetTenantHandler
{
    Task<Result<GetTenantResponse, Failure>> HandleAsync(string tenantId, CancellationToken cancel = default);
}
