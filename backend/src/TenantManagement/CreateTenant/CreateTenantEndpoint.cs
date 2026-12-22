using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TenantManagement.CreateTenant;

public static class CreateTenantEndpoint
{
    public record Request(string Name);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/admin/tenants",
            async (
                Request request,
                ICreateTenantHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(new CreateTenantCommand(request.Name), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Created($"/api/v1/admin/tenants/{result.Value.TenantId}", result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"));
    }
}
