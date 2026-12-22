using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.GetAuditExport;

public interface IGetAuditExportHandler
{
    Task<Result<GetAuditExportResponse, Failure>> HandleAsync(
        GetAuditExportQuery query, CancellationToken cancel = default);
}
