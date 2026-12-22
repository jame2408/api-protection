using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.ReactivateTenant;

public interface IReactivateTenantHandler
{
    Task<Result<ReactivateTenantResponse, Failure>> HandleAsync(
        ReactivateTenantCommand command, CancellationToken cancel = default);
}
