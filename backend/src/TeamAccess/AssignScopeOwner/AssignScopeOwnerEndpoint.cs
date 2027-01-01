using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TeamAccess.RegisterScope;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.AssignScopeOwner;

public static class AssignScopeOwnerEndpoint
{
    /// <param name="TeamId">Null reclaims the scope. Required, so an empty body cannot reclaim by accident.</param>
    public record Request(
        [property: Description("新的擁有團隊；null 表示收回"), JsonRequired, Required]
        Guid? TeamId,
        [property: Description("true 表示明知會影響既有金鑰仍要變更")]
        bool Force = false);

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
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"))
            .WithName("AssignScopeOwner")
            .WithSummary("指派或收回 scope 擁有者")
            .WithDescription(
                "`teamId` 給團隊即指派或轉移；給 `null` 是收回，scope 變成 `Disabled`，不能再用於新建或輪替金鑰。"
                + "仍有生效中的授權包含它時回 409 `SCOPE_IN_ACTIVE_GRANT`。"
                + "會使既有金鑰無法照原樣輪替時，沒帶 `force: true` 回 409 `SCOPE_IN_USE`，什麼都不改。")
            .WithTags("Scope")
            .Produces<ScopeOwnerResponse>()
            .ProducesFailureDetails<ScopeInUseDetails>(TeamFailureCodes.ScopeInUse)
            .ProducesFailures(
                TeamFailureCodes.ScopeNotFound,
                TeamFailureCodes.TeamNotFound,
                TeamFailureCodes.ScopeInvalidStateTransition,
                TeamFailureCodes.ScopeInActiveGrant,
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
