using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.ReactivateTenant;

public class ReactivateTenantHandler(ITenantRepository repository) : IReactivateTenantHandler
{
    public async Task<Result<ReactivateTenantResponse, Failure>> HandleAsync(
        ReactivateTenantCommand command, CancellationToken cancel = default)
    {
        var tenant = await repository.GetByIdAsync(command.TenantId, cancel);

        tenant!.Reactivate();
        await repository.SaveChangesAsync(cancel);

        return new ReactivateTenantResponse(tenant.Id, tenant.Name, tenant.Status);
    }
}
