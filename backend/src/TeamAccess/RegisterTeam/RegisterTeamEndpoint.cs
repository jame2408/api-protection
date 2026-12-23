using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.RegisterTeam;

public static class RegisterTeamEndpoint
{
    public record Request(string Name, string ConsumerId, IReadOnlyList<string>? AdminSubjects);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/teams",
            async (
                string tenantId,
                Request request,
                IRegisterTeamHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new RegisterTeamCommand(
                    tenantId, request.Name, request.ConsumerId, request.AdminSubjects,
                    Actor.FromClaims(httpContext.User));
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Created($"/api/v1/tenants/{tenantId}/teams/{result.Value.TeamId}", result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "PlatformAdmin"));
    }
}
