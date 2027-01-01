using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.RequestAccess;

public static class RequestAccessEndpoint
{
    public record Request(
        [property: Description("提供方團隊")]
        Guid ProviderTeamId,
        [property: Description("要使用的 scope，須全部屬於提供方"), Required, MinLength(1), MaxLength(100)]
        IReadOnlyList<string>? Scopes,
        [property: Description("申請理由"), Required, MaxLength(InputLimits.MaxTextLength)]
        string? Justification);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/teams/{teamId:guid}/access-requests",
            async (
                string tenantId,
                Guid teamId,
                Request request,
                IRequestAccessHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new RequestAccessCommand(
                    tenantId, teamId, request.ProviderTeamId, request.Scopes, request.Justification,
                    Actor.FromClaims(httpContext.User));
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Created(
                        $"/api/v1/tenants/{tenantId}/access-grants/{result.Value.GrantId}", result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin"))
            .WithName("RequestAccess")
            .WithSummary("申請存取授權")
            .WithDescription(
                "`teamId` 是使用方團隊，限其管理者。申請使用提供方團隊已核可的 scope，由提供方團隊管理者審核。"
                + "同一對團隊只能有一筆待審或生效的授權。授權沒有到期日。")
            .WithTags("存取授權")
            .Produces<AccessGrantView>(StatusCodes.Status201Created)
            .ProducesFailures(
                TeamFailureCodes.TeamNotFound,
                AccessGrantFailureCodes.ValidationErrorSelfRequest,
                AccessGrantFailureCodes.ValidationErrorJustificationEmpty,
                AccessGrantFailureCodes.ValidationErrorJustificationTooLong,
                AccessGrantFailureCodes.ValidationErrorScopesEmpty,
                AccessGrantFailureCodes.ValidationErrorScopesTooMany,
                AccessGrantFailureCodes.ScopeNotOwnedByProvider,
                AccessGrantFailureCodes.AlreadyExists);
    }
}
