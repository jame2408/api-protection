using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.Queries;

public static class TeamQueryEndpoints
{
    private static readonly string[] Readers = ["TenantAdmin", "Consumer", "PlatformAdmin", "SecurityAdmin"];

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/teams",
            async (
                string tenantId,
                int? pageSize,
                string? cursor,
                ITeamQueryHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.ListAsync(
                    tenantId, Viewer.From(httpContext.User), pageSize, cursor, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole(Readers));

        app.MapGet(
            "/api/v1/tenants/{tenantId}/teams/{teamId:guid}",
            async (
                string tenantId,
                Guid teamId,
                ITeamQueryHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.GetAsync(tenantId, teamId, Viewer.From(httpContext.User), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(Readers));

        app.MapGet(
            "/api/v1/tenants/{tenantId}/teams/{teamId:guid}/scopes",
            async (
                string tenantId,
                Guid teamId,
                ITeamQueryHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.ListScopesAsync(tenantId, teamId, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(Readers));
    }
}
