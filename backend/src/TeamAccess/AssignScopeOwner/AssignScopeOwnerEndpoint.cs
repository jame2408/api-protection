using System.Text.Json.Serialization;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.AssignScopeOwner;

public static class AssignScopeOwnerEndpoint
{
    /// <param name="TeamId">Null reclaims the scope. Required, so an empty body cannot reclaim by accident.</param>
    public record Request([property: JsonRequired] Guid? TeamId, bool Force = false);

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
                var result = await handler.HandleAsync(new AssignScopeOwnerCommand(scope, request.TeamId, request.Force), cancel);

                if (result.IsFailure)
                    return ApiProblem.FromFailure(result.Error, httpContext);

                return result.Value.InUse is { } impact
                    ? InUse(impact, httpContext)
                    : Results.Ok(result.Value.Assigned);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"));
    }

    private static IResult InUse(ScopeKeyImpact impact, HttpContext httpContext)
        => ApiProblem.FromFailure(
            FailureProvider.CreateFailure(TeamFailureCodes.ScopeInUse), httpContext,
            new Dictionary<string, object?>
            {
                ["affectedKeys"] = impact.Keys,
                ["affectedTenants"] = impact.Tenants,
            });
}
