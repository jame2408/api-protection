using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.SearchAuditLogs;

public interface ISearchAuditLogsHandler
{
    Task<Result<SearchAuditLogsResponse, Failure>> HandleAsync(
        SearchAuditLogsQuery query, CancellationToken cancel = default);
}
