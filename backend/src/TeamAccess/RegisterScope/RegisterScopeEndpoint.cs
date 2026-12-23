using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.RegisterScope;

public static class RegisterScopeEndpoint
{
    public record Request(string Name);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/teams/{teamId:guid}/scopes",
            async (
                string tenantId,
                Guid teamId,
                Request request,
                IRegisterScopeHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new RegisterScopeCommand(
                    tenantId, teamId, request.Name, Actor.FromClaims(httpContext.User));
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Created(
                        $"/api/v1/tenants/{tenantId}/teams/{teamId}/scopes", result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin"));
    }
}
