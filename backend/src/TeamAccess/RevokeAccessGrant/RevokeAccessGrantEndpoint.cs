using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.RevokeAccessGrant;

public static class RevokeAccessGrantEndpoint
{
    public record Request(string? Reason);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/access-grants/{grantId:guid}/revoke",
            async (
                string tenantId,
                Guid grantId,
                Request request,
                IRevokeAccessGrantHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var user = httpContext.User;
                var command = new RevokeAccessGrantCommand(
                    tenantId, grantId, request.Reason, Actor.FromClaims(user),
                    user.IsInRole("SecurityAdmin") || user.IsInRole("PlatformAdmin"));
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(
                "TenantAdmin", "Consumer", "PlatformAdmin", "SecurityAdmin"));
    }
}
