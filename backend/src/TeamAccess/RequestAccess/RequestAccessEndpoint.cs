using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.RequestAccess;

public static class RequestAccessEndpoint
{
    public record Request(Guid ProviderTeamId, IReadOnlyList<string>? Scopes, string? Justification);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/teams/{teamId:guid}/access-requests",
            async (
                string tenantId,
                Guid teamId,
                Request request,
                IRequestAccessHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new RequestAccessCommand(
                    tenantId, teamId, request.ProviderTeamId, request.Scopes, request.Justification,
                    Actor.FromClaims(httpContext.User));
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Created(
                        $"/api/v1/tenants/{tenantId}/access-grants/{result.Value.GrantId}", result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin"));
    }
}
