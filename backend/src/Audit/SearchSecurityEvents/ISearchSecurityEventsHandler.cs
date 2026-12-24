using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.SearchSecurityEvents;

public interface ISearchSecurityEventsHandler
{
    Task<Result<SearchSecurityEventsResponse, Failure>> HandleAsync(
        SearchSecurityEventsQuery query, CancellationToken cancel = default);
}
