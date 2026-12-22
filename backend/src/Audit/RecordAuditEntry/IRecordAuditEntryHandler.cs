using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.RecordAuditEntry;

public interface IRecordAuditEntryHandler
{
    Task<Result<RecordAuditEntryResponse, Failure>> HandleAsync(
        DomainEventEnvelope envelope, CancellationToken cancel = default);
}
