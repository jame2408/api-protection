using System.ComponentModel;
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
    public record Request(
        [property: Description("是否只能發給 Signature 金鑰"), JsonRequired]
        bool Required,
        [property: Description("true 表示明知有 Bearer 金鑰持有它仍要開啟")]
        bool Force = false);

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
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"))
            .WithName("SetScopeSignatureRequirement")
            .WithSummary("設定 scope 是否要求簽章")
            .WithDescription(
                "適用 `Approved`、`Disabled` 的 scope。開啟時若有 `Bearer` 金鑰持有它且沒帶 `force: true`，"
                + "回 409 `SCOPE_IN_USE`，什麼都不改。")
            .WithTags("Scope")
            .Produces<SignatureRequirementView>()
            .ProducesFailureDetails<ScopeInUseDetails>(TeamFailureCodes.ScopeInUse)
            .ProducesFailures(
                TeamFailureCodes.ScopeNotFound,
                TeamFailureCodes.ScopeInvalidStateTransition,
                TeamFailureCodes.ScopeInUse);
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
