using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TenantManagement.ListTenants;

public static class ListTenantsEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/admin/tenants",
            async (
                TenantStatus? status,
                string? name,
                int? pageSize,
                string? cursor,
                IListTenantsHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var filter = new TenantListFilter(status, name);
                var result = await handler.HandleAsync(new ListTenantsQuery(filter, pageSize, cursor), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin", "SecurityAdmin"));
    }
}
