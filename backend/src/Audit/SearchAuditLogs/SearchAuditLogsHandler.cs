using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.SearchAuditLogs;

public class SearchAuditLogsHandler(IAuditEntryRepository repository) : ISearchAuditLogsHandler
{
    private const int DefaultPageSize = 20;

    public async Task<Result<SearchAuditLogsResponse, Failure>> HandleAsync(
        SearchAuditLogsQuery query, CancellationToken cancel = default)
    {
        if (query.Filter.Action is { } action && !AuditActions.All.Contains(action))
            return FailureProvider.CreateFailure(SearchAuditLogsFailureCodes.ValidationErrorUnknownAction);

        var pageSize = query.PageSize ?? DefaultPageSize;
        var page = await repository.SearchAsync(new AuditSearchCriteria(query.Filter, pageSize), cancel);

        return new SearchAuditLogsResponse(
            page.Entries.Select(AuditEntryView.From).ToList(), NextCursor: null, page.TotalCount);
    }
}
