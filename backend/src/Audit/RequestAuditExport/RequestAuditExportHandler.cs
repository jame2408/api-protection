using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.RequestAuditExport;

public class RequestAuditExportHandler(IAuditExportJobRepository repository, TimeProvider clock)
    : IRequestAuditExportHandler
{
    public async Task<Result<RequestAuditExportResponse, Failure>> HandleAsync(
        RequestAuditExportCommand command, CancellationToken cancel = default)
    {
        if (command.TimeFrom is not { } timeFrom || command.TimeTo is not { } timeTo)
            return FailureProvider.CreateFailure(RequestAuditExportFailureCodes.ValidationErrorTimeRangeRequired);
        if (timeFrom > timeTo)
            return FailureProvider.CreateFailure(RequestAuditExportFailureCodes.ValidationErrorTimeRangeInvalid);

        AuditExportFormat? format = command.Format switch
        {
            "JSON" => AuditExportFormat.Json,
            "CSV" => AuditExportFormat.Csv,
            _ => null,
        };
        if (format is null)
            return FailureProvider.CreateFailure(RequestAuditExportFailureCodes.ValidationErrorFormatUnsupported);

        var job = new AuditExportJob
        {
            Id = Guid.NewGuid(),
            TenantId = command.TenantId,
            TimeFrom = timeFrom.ToUniversalTime(),
            TimeTo = timeTo.ToUniversalTime(),
            Format = format.Value,
            RequestedBy = command.RequestedBy,
            CreatedAt = clock.GetUtcNow(),
        };
        job.RecordRequest();
        if (!await repository.TryAddAsync(job, AuditExportJob.MaxProcessingPerTenant, cancel))
            return FailureProvider.CreateFailure(RequestAuditExportFailureCodes.ExportLimitExceeded);

        return new RequestAuditExportResponse(
            AuditExportIds.Format(job.Id),
            job.Status.ToString(),
            job.CreatedAt + AuditExportIds.EstimatedDuration);
    }
}
