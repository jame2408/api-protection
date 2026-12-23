using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.GetTenant;

public class GetTenantHandler(ITenantRepository repository) : IGetTenantHandler
{
    public async Task<Result<TenantView, Failure>> HandleAsync(
        string tenantId, CancellationToken cancel = default)
    {
        var tenant = await repository.GetByIdAsync(tenantId, cancel);
        if (tenant is null)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.NotFound);

        return TenantView.From(tenant);
    }
}
