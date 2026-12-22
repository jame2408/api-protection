using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.ProcessAuditExports;

public interface IProcessAuditExportsHandler
{
    Task<Result<ProcessAuditExportsResponse, Failure>> HandleAsync(CancellationToken cancel = default);
}
