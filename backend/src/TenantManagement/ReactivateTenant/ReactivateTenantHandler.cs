using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.ReactivateTenant;

public class ReactivateTenantHandler(ITenantRepository repository, TimeProvider clock) : IReactivateTenantHandler
{
    public async Task<Result<ReactivateTenantResponse, Failure>> HandleAsync(
        ReactivateTenantCommand command, CancellationToken cancel = default)
    {
        var tenant = await repository.GetByIdAsync(command.TenantId, cancel);

        if (tenant is null)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.NotFound);

        var reactivated = tenant.Reactivate(clock.GetUtcNow());
        if (reactivated.IsFailure)
            return reactivated.Error;

        await repository.SaveChangesAsync(cancel);

        return new ReactivateTenantResponse(tenant.Id, tenant.Name, tenant.Status);
    }
}
