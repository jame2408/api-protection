using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.GetAuditExport;

public class GetAuditExportHandler(IAuditExportJobRepository repository) : IGetAuditExportHandler
{
    public async Task<Result<GetAuditExportResponse, Failure>> HandleAsync(
        GetAuditExportQuery query, CancellationToken cancel = default)
    {
        var job = AuditExportIds.Parse(query.ExportId) is { } id
            ? await repository.GetAsync(id, query.TenantId, cancel)
            : null;
        if (job is null)
            return FailureProvider.CreateFailure(GetAuditExportFailureCodes.NotFound);

        return new GetAuditExportResponse(
            AuditExportIds.Format(job.Id),
            job.Status,
            job.Format,
            job.CreatedAt + AuditExportIds.EstimatedDuration,
            job is { Status: AuditExportStatus.Completed, FileId: { } fileId }
                ? repository.ReadFileAsync(fileId, job.ChunkCount, cancel)
                : null,
            job.FailureReason);
    }
}
