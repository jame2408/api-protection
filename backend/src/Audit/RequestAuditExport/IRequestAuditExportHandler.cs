using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.RequestAuditExport;

public interface IRequestAuditExportHandler
{
    Task<Result<RequestAuditExportResponse, Failure>> HandleAsync(
        RequestAuditExportCommand command, CancellationToken cancel = default);
}
