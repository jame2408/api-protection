using ApiKeyManagement.Audit.Domain;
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
                DateTimeOffset? timeFrom,
                DateTimeOffset? timeTo,
                string? actor,
                string? action,
                string? resourceType,
                Guid? resourceId,
                int? pageSize,
                string? cursor,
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
            .RequireAuthorization(policy => policy.RequireRole(AuditRoles.Readers));
    }
}
