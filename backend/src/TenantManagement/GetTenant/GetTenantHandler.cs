using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.GetTenant;

public class GetTenantHandler(ITenantRepository repository) : IGetTenantHandler
{
    public async Task<Result<GetTenantResponse, Failure>> HandleAsync(
        string tenantId, CancellationToken cancel = default)
    {
        var tenant = await repository.GetByIdAsync(tenantId, cancel);
        if (tenant is null)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.NotFound);

        return new GetTenantResponse(tenant.Id, tenant.Name, tenant.Status, tenant.CreatedAt);
    }
}
