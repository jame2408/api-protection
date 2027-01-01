using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.RevokeAccessGrant;

public static class RevokeAccessGrantEndpoint
{
    public record Request(
        [property: Description("收回原因"), Required, MaxLength(InputLimits.MaxTextLength)]
        string? Reason);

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
                "TenantAdmin", "Consumer", "PlatformAdmin", "SecurityAdmin"))
            .WithName("RevokeAccessGrant")
            .WithSummary("收回存取授權")
            .WithDescription(
                "限提供方團隊管理者、SecurityAdmin 或 PlatformAdmin。只適用 `Active`。"
                + "掛著這個授權的金鑰會一併撤銷。回 409 `CONFLICT` 時重送即可。")
            .WithTags("存取授權")
            .Produces<AccessGrantView>()
            .ProducesFailures(
                AccessGrantFailureCodes.NotFound,
                TeamFailureCodes.TeamNotFound,
                AccessGrantFailureCodes.ValidationErrorReasonEmpty,
                AccessGrantFailureCodes.ValidationErrorReasonTooLong,
                AccessGrantFailureCodes.InvalidStateTransition);
    }
}
