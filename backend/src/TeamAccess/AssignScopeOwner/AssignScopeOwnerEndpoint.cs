using System.Text.Json.Serialization;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.AssignScopeOwner;

public static class AssignScopeOwnerEndpoint
{
    /// <param name="TeamId">Null reclaims the scope. Required, so an empty body cannot reclaim by accident.</param>
    public record Request([property: JsonRequired] Guid? TeamId);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut(
            "/api/v1/admin/scopes/{scope}/owner",
            async (
                string scope,
                Request request,
                IAssignScopeOwnerHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(new AssignScopeOwnerCommand(scope, request.TeamId), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"));
    }
}
