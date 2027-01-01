using System.ComponentModel;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Audit.SearchSecurityEvents;

public static class SearchSecurityEventsEndpoint
{
    /// <summary>No total: counting a log under attack costs more than the page itself.</summary>
    public record Page(IReadOnlyList<SecurityEventView> Data, CursorPagination Pagination);

    public record CursorPagination(string? NextCursor, bool HasMore);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/admin/security-events",
            async (
                [Description("只列該類型的事件"), SecurityEventTypeValues] string? type,
                [Description("只列該使用者（權杖的 sub）的事件")] string? subject,
                [Description("只列該來源位址的事件")] string? sourceIp,
                [Description("只列與該租戶有關的事件（來源或目標）")] string? tenantId,
                [Description("只列在這個時間之後首次發生的")] DateTimeOffset? from,
                [Description("只列在這個時間之前首次發生的")] DateTimeOffset? to,
                [Description(PagingParameterDescriptions.PageSize)] int? pageSize,
                [Description(PagingParameterDescriptions.Cursor)] string? cursor,
                ISearchSecurityEventsHandler handler,
                ISecurityEventRecorder events,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var filter = new SecurityEventFilter(type, subject, sourceIp, tenantId, from, to);
                var result = await handler.HandleAsync(
                    new SearchSecurityEventsQuery(filter, pageSize, cursor), cancel);

                if (result.IsFailure)
                    return ApiProblem.FromFailure(result.Error, httpContext);

                events.RecordAuditAccess(httpContext, "security_events");
                var page = result.Value;

                return Results.Ok(new Page(
                    page.Events, new CursorPagination(page.NextCursor, page.NextCursor is not null)));
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin", "SecurityAdmin"))
            .WithName("SearchSecurityEvents")
            .WithSummary("查詢安全事件")
            .WithDescription(
                "認證、授權與金鑰驗證的拒絕、跨租戶存取與管理介面登入，依首次發生時間由新到舊。分頁沒有 `totalCount`。")
            .WithTags("安全事件")
            .Produces<Page>()
            .ProducesFailures(
                SearchSecurityEventsFailureCodes.ValidationErrorUnknownType,
                PagingFailureCodes.ValidationErrorCursorInvalid,
                PagingFailureCodes.ValidationErrorPageSizeTooLarge,
                PagingFailureCodes.ValidationErrorPageSizeTooSmall);
    }
}
