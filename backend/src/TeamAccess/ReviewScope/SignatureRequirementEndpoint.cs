using System.Text.Json.Serialization;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.ReviewScope;

public static class SignatureRequirementEndpoint
{
    /// <param name="Required">Mandatory, so an empty body cannot turn the requirement off.</param>
    public record Request([property: JsonRequired] bool Required, bool Force = false);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut(
            "/api/v1/admin/scopes/{scope}/signature-requirement",
            async (
                string scope,
                Request request,
                ISignatureRequirementHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new SignatureRequirementCommand(scope, request.Required, request.Force);
                var result = await handler.HandleAsync(command, cancel);

                if (result.IsFailure)
                    return ApiProblem.FromFailure(result.Error, httpContext);

                return result.Value.InUse is { } impact
                    ? InUse(impact, httpContext)
                    : Results.Ok(result.Value.Changed);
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
