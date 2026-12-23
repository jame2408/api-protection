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

    public record ReasonRequest(string? Reason);

    public record ScopesRequest(IReadOnlyList<string>? Scopes);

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

        app.MapPost(
            Route + "approve-amendment",
            async (
                string tenantId,
                Guid grantId,
                IAccessGrantWorkflowHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new GrantCommand(tenantId, grantId, Actor.FromClaims(httpContext.User));

                return Respond(await handler.ApproveAmendmentAsync(command, cancel), httpContext);
            })
            .RequireAuthorization(policy => policy.RequireRole(Members));

        app.MapPost(
            Route + "reject",
            async (
                string tenantId,
                Guid grantId,
                ReasonRequest request,
                IAccessGrantWorkflowHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new GrantCommand(
                    tenantId, grantId, Actor.FromClaims(httpContext.User), request.Reason);

                return Respond(await handler.RejectAsync(command, cancel), httpContext);
            })
            .RequireAuthorization(policy => policy.RequireRole(Members));

        app.MapPost(
            Route + "reject-amendment",
            async (
                string tenantId,
                Guid grantId,
                ReasonRequest request,
                IAccessGrantWorkflowHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new GrantCommand(
                    tenantId, grantId, Actor.FromClaims(httpContext.User), request.Reason);

                return Respond(await handler.RejectAmendmentAsync(command, cancel), httpContext);
            })
            .RequireAuthorization(policy => policy.RequireRole(Members));

        app.MapPost(
            Route + "amend",
            async (
                string tenantId,
                Guid grantId,
                ScopesRequest request,
                IAccessGrantWorkflowHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new GrantCommand(
                    tenantId, grantId, Actor.FromClaims(httpContext.User), Scopes: request.Scopes);

                return Respond(await handler.AmendAsync(command, cancel), httpContext);
            })
            .RequireAuthorization(policy => policy.RequireRole(Members));
    }

    private static IResult Respond(Result<AccessGrantView, Failure> result, HttpContext httpContext)
        => result.IsFailure ? ApiProblem.FromFailure(result.Error, httpContext) : Results.Ok(result.Value);
}
