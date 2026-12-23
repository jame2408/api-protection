using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.ReviewScope;

public static class ReviewScopeEndpoints
{
    public record RejectRequest(string? Reason);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/admin/scopes/{scope}/approve",
            async (
                string scope,
                IApproveScopeHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(new ApproveScopeCommand(scope), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"));

        app.MapPost(
            "/api/v1/admin/scopes/{scope}/reject",
            async (
                string scope,
                RejectRequest request,
                IRejectScopeHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(new RejectScopeCommand(scope, request.Reason), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.NoContent();
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"));
    }
}
