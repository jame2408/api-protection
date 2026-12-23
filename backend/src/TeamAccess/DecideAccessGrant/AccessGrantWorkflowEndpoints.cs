using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.DecideAccessGrant;

public static class AccessGrantWorkflowEndpoints
{
    private const string Route = "/api/v1/tenants/{tenantId}/access-grants/{grantId:guid}/";

    private static readonly string[] Members = ["TenantAdmin", "Consumer", "PlatformAdmin"];

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            Route + "approve",
            async (
                string tenantId,
                Guid grantId,
                IAccessGrantWorkflowHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new GrantCommand(tenantId, grantId, Actor.FromClaims(httpContext.User));

                return Respond(await handler.ApproveAsync(command, cancel), httpContext);
            })
            .RequireAuthorization(policy => policy.RequireRole(Members));
    }

    private static IResult Respond(Result<AccessGrantView, Failure> result, HttpContext httpContext)
        => result.IsFailure ? ApiProblem.FromFailure(result.Error, httpContext) : Results.Ok(result.Value);
}
