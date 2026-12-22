using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.CreateTenant;

public interface ICreateTenantHandler
{
    Task<Result<CreateTenantResponse, Failure>> HandleAsync(
        CreateTenantCommand command, CancellationToken cancel = default);
}
