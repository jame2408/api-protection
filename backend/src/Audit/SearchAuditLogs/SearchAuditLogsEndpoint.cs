using System.ComponentModel;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Audit.SearchAuditLogs;

public static class SearchAuditLogsEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/audit-logs",
            async (
                string tenantId,
                [Description("只列這個時間之後發生的")] DateTimeOffset? timeFrom,
                [Description("只列這個時間之前發生的")] DateTimeOffset? timeTo,
                [Description("只列該執行者 ID 的紀錄")] string? actor,
                [Description("只列該操作類型的紀錄"), AuditActionValues] string? action,
                [Description("只列該資源類型的紀錄，例如 ApiKey、AccessPolicy、SecurityAlert、Team、AccessGrant、Scope、User")] string? resourceType,
                [Description("只列該資源的紀錄")] Guid? resourceId,
                [Description(PagingParameterDescriptions.PageSize)] int? pageSize,
                [Description(PagingParameterDescriptions.Cursor)] string? cursor,
                ISearchAuditLogsHandler handler,
                ISecurityEventRecorder events,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var filter = new AuditFilter(
                    tenantId, timeFrom, timeTo, actor, action, resourceType, resourceId?.ToString());
                var result = await handler.HandleAsync(new SearchAuditLogsQuery(filter, pageSize, cursor), cancel);

                if (result.IsFailure)
                    return ApiProblem.FromFailure(result.Error, httpContext);

                events.RecordAuditAccess(httpContext, "audit", tenantId);
                var page = result.Value;

                return Results.Ok(new PagedResponse<AuditEntryView>(
                    page.Entries,
                    new Pagination(page.NextCursor, page.NextCursor is not null, page.TotalCount)));
            })
            .RequireAuthorization(policy => policy.RequireRole(AuditRoles.Readers))
            .WithName("SearchAuditLogs")
            .WithSummary("查詢稽核紀錄")
            .WithDescription("租戶的管理操作紀錄，依發生時間由新到舊。")
            .WithTags("稽核紀錄")
            .Produces<PagedResponse<AuditEntryView>>()
            .ProducesFailures(
                SearchAuditLogsFailureCodes.ValidationErrorUnknownAction,
                PagingFailureCodes.ValidationErrorCursorInvalid,
                PagingFailureCodes.ValidationErrorPageSizeTooLarge,
                PagingFailureCodes.ValidationErrorPageSizeTooSmall);
    }
}
