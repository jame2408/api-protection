using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.RegisterScope;

public static class RegisterScopeEndpoint
{
    public record Request(
        [property: Description("`resource:action`，兩段各為小寫英數、`-`、`_`、`.`")]
        [property: MaxLength(200), RegularExpression("^[a-z0-9._-]+:[a-z0-9._-]+$")]
        string Name);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/teams/{teamId:guid}/scopes",
            async (
                string tenantId,
                Guid teamId,
                Request request,
                IRegisterScopeHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new RegisterScopeCommand(
                    tenantId, teamId, request.Name, Actor.FromClaims(httpContext.User));
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Created(
                        $"/api/v1/tenants/{tenantId}/teams/{teamId}/scopes", result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin"))
            .WithName("RegisterScope")
            .WithSummary("登錄 scope")
            .WithDescription(
                "團隊管理者為自己的團隊登錄 scope。狀態是 `Pending`，平台管理員核可後才能用於金鑰與授權。"
                + "每個租戶最多 50 個待核可。")
            .WithTags("Scope")
            .Produces<ScopeOwnerResponse>(StatusCodes.Status201Created)
            .ProducesFailures(
                TeamFailureCodes.TeamNotFound,
                TeamFailureCodes.ValidationErrorScopeNameInvalid,
                TeamFailureCodes.ScopeNameDuplicate,
                TeamFailureCodes.ScopePendingLimitExceeded);
    }
}
