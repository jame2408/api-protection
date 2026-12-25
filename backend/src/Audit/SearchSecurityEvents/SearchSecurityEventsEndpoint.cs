using ApiKeyManagement.Audit.Domain;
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
                string? type,
                string? subject,
                string? sourceIp,
                string? tenantId,
                DateTimeOffset? from,
                DateTimeOffset? to,
                int? pageSize,
                string? cursor,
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
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin", "SecurityAdmin"));
    }
}
