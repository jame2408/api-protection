using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.ListScopes;

public static class ListScopesEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/scopes",
            async (IListScopesHandler handler, HttpContext httpContext, CancellationToken cancel) =>
            {
                var user = httpContext.User;
                // 混有租戶角色時從嚴（同 TenantScopeFilter）。
                var query = new ListScopesQuery(
                    user.FindFirst("tenantId")?.Value,
                    SeesAll: !user.IsInRole("TenantAdmin") && !user.IsInRole("Consumer"));
                var result = await handler.HandleAsync(query, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy =>
                policy.RequireRole("PlatformAdmin", "SecurityAdmin", "TenantAdmin", "Consumer"));
    }
}
