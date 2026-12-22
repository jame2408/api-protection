using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.SearchAuditLogs;

public class SearchAuditLogsHandler(IAuditEntryRepository repository) : ISearchAuditLogsHandler
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;

    public async Task<Result<SearchAuditLogsResponse, Failure>> HandleAsync(
        SearchAuditLogsQuery query, CancellationToken cancel = default)
    {
        if (query.Filter.Action is { } action && !AuditActions.All.Contains(action))
            return FailureProvider.CreateFailure(SearchAuditLogsFailureCodes.ValidationErrorUnknownAction);

        var pageSize = query.PageSize ?? DefaultPageSize;
        if (pageSize < 1)
            return FailureProvider.CreateFailure(SearchAuditLogsFailureCodes.ValidationErrorPageSizeTooSmall);

        if (pageSize > MaxPageSize)
            return FailureProvider.CreateFailure(SearchAuditLogsFailureCodes.ValidationErrorPageSizeTooLarge);

        AuditCursor? after = null;
        if (query.Cursor is not null)
        {
            after = AuditCursorCodec.Decode(query.Cursor);
            if (after is null)
                return FailureProvider.CreateFailure(SearchAuditLogsFailureCodes.ValidationErrorCursorInvalid);
        }

        // 多取一筆即可知道有沒有下一頁。
        var page = await repository.SearchAsync(
            new AuditSearchCriteria(query.Filter, pageSize + 1, after), cancel);
        var entries = page.Entries.Take(pageSize).ToList();
        var nextCursor = page.Entries.Count > pageSize
            ? AuditCursorCodec.Encode(new AuditCursor(entries[^1].OccurredAt, entries[^1].EventId))
            : null;

        return new SearchAuditLogsResponse(
            entries.Select(AuditEntryView.From).ToList(), nextCursor, page.TotalCount);
    }
}
