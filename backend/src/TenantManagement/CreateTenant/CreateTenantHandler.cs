using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.CreateTenant;

public class CreateTenantHandler(
    ITenantRepository repository,
    TimeProvider clock
) : ICreateTenantHandler
{
    public async Task<Result<CreateTenantResponse, Failure>> HandleAsync(
        CreateTenantCommand command, CancellationToken cancel = default)
    {
        var name = EntityName.Normalize(command.Name);
        if (name.IsFailure)
            return name.Error;

        if (await repository.ExistsByNameAsync(name.Value, cancel))
            return FailureProvider.CreateFailure(TenantManagementFailureCodes.TenantNameDuplicate);

        var tenant = Tenant.Create(Guid.NewGuid().ToString(), name.Value, clock.GetUtcNow());

        repository.Add(tenant);
        await repository.SaveChangesAsync(cancel);

        return new CreateTenantResponse(tenant.Id, tenant.Name, tenant.Status, tenant.CreatedAt);
    }
}
