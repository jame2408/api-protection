using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.SuspendTenant;

public interface ISuspendTenantHandler
{
    Task<Result<SuspendTenantResponse, Failure>> HandleAsync(
        SuspendTenantCommand command, CancellationToken cancel = default);
}
