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
                int? pageSize,
                ISearchAuditLogsHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(new SearchAuditLogsQuery(tenantId, pageSize), cancel);

                if (result.IsFailure)
                    return ApiProblem.FromFailure(result.Error, httpContext);

                var page = result.Value;

                return Results.Ok(new PagedResponse<AuditEntryView>(
                    page.Entries,
                    new Pagination(page.NextCursor, page.NextCursor is not null, page.TotalCount)));
            })
            .RequireAuthorization(policy => policy.RequireRole(AuditRoles.Readers));
    }
}
