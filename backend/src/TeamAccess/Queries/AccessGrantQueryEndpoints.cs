using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.Queries;

public static class AccessGrantQueryEndpoints
{
    private static readonly string[] Readers = ["TenantAdmin", "Consumer", "PlatformAdmin", "SecurityAdmin"];

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/access-grants",
            async (
                string tenantId,
                Guid? providerTeamId,
                Guid? consumerTeamId,
                AccessGrantStatus? status,
                int? pageSize,
                string? cursor,
                IAccessGrantQueryHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var query = new ListAccessGrantsQuery(
                    tenantId, providerTeamId, consumerTeamId, status, Viewer.From(httpContext.User),
                    pageSize, cursor);
                var result = await handler.ListAsync(query, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole(Readers));

        app.MapGet(
            "/api/v1/tenants/{tenantId}/access-grants/{grantId:guid}",
            async (
                string tenantId,
                Guid grantId,
                IAccessGrantQueryHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.GetAsync(tenantId, grantId, Viewer.From(httpContext.User), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(Readers));
    }
}
