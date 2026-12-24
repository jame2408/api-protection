using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Audit.SearchAuditLogs;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.SearchSecurityEvents;

public class SearchSecurityEventsHandler(ISecurityEventRepository repository) : ISearchSecurityEventsHandler
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;

    public async Task<Result<SearchSecurityEventsResponse, Failure>> HandleAsync(
        SearchSecurityEventsQuery query, CancellationToken cancel = default)
    {
        if (query.Filter.Type is { } type && !SecurityEventTypes.All.Contains(type))
            return FailureProvider.CreateFailure(SearchSecurityEventsFailureCodes.ValidationErrorUnknownType);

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

        // 多取一筆即可知道有沒有下一頁；不算總數。
        var rows = await repository.SearchAsync(query.Filter, after, pageSize + 1, cancel);
        var page = rows.Take(pageSize).ToList();
        var nextCursor = rows.Count > pageSize
            ? AuditCursorCodec.Encode(new AuditCursor(page[^1].FirstSeenAt, page[^1].EventId))
            : null;

        return new SearchSecurityEventsResponse(page.Select(SecurityEventView.From).ToList(), nextCursor);
    }
}
