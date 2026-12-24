using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.SuspendTenant;

public class SuspendTenantHandler(ITenantRepository repository, TimeProvider clock) : ISuspendTenantHandler
{
    public async Task<Result<SuspendTenantResponse, Failure>> HandleAsync(
        SuspendTenantCommand command, CancellationToken cancel = default)
    {
        var tenant = await repository.GetByIdAsync(command.TenantId, cancel);

        if (tenant is null)
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.NotFound);

        var suspended = tenant.Suspend(command.Reason, clock.GetUtcNow());
        if (suspended.IsFailure)
            return suspended.Error;

        await repository.SaveChangesAsync(cancel);

        return new SuspendTenantResponse(tenant.Id, tenant.Name, tenant.Status);
    }
}
