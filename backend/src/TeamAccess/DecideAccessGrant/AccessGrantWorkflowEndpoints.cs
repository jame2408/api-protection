using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.DecideAccessGrant;

public static class AccessGrantWorkflowEndpoints
{
    private const string Route = "/api/v1/tenants/{tenantId}/access-grants/{grantId:guid}/";

    private static readonly string[] Members = ["TenantAdmin", "Consumer", "PlatformAdmin"];

    public record ReasonRequest(
        [property: Description("拒絕原因"), Required, MaxLength(InputLimits.MaxTextLength)]
        string? Reason);

    public record ScopesRequest(
        [property: Description("變更後的完整 scope 清單"), Required, MinLength(1), MaxLength(100)]
        IReadOnlyList<string>? Scopes);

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
            .RequireAuthorization(policy => policy.RequireRole(Members))
            .WithName("ApproveAccessGrant")
            .WithSummary("核准存取授權")
            .WithDescription("限提供方團隊管理者。只適用 `Requested`。")
            .WithTags("存取授權")
            .Produces<AccessGrantView>()
            .ProducesFailures(
                AccessGrantFailureCodes.ScopeNotOwnedByProvider,
                AccessGrantFailureCodes.NotFound,
                TeamFailureCodes.TeamNotFound,
                AccessGrantFailureCodes.InvalidStateTransition);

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
            .RequireAuthorization(policy => policy.RequireRole(Members))
            .WithName("ApproveAccessGrantAmendment")
            .WithSummary("核准授權變更")
            .WithDescription("限提供方團隊管理者。`Active` 且有待審的變更時，以 `pendingScopes` 取代 `scopes`。")
            .WithTags("存取授權")
            .Produces<AccessGrantView>()
            .ProducesFailures(
                AccessGrantFailureCodes.ScopeNotOwnedByProvider,
                AccessGrantFailureCodes.NotFound,
                TeamFailureCodes.TeamNotFound,
                AccessGrantFailureCodes.InvalidStateTransition);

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
            .RequireAuthorization(policy => policy.RequireRole(Members))
            .WithName("RejectAccessGrant")
            .WithSummary("拒絕存取授權")
            .WithDescription("限提供方團隊管理者。只適用 `Requested`。")
            .WithTags("存取授權")
            .Produces<AccessGrantView>()
            .ProducesFailures(
                AccessGrantFailureCodes.ValidationErrorReasonEmpty,
                AccessGrantFailureCodes.ValidationErrorReasonTooLong,
                AccessGrantFailureCodes.NotFound,
                TeamFailureCodes.TeamNotFound,
                AccessGrantFailureCodes.InvalidStateTransition);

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
            .RequireAuthorization(policy => policy.RequireRole(Members))
            .WithName("RejectAccessGrantAmendment")
            .WithSummary("拒絕授權變更")
            .WithDescription("限提供方團隊管理者。丟棄待審的變更，授權維持原內容。")
            .WithTags("存取授權")
            .Produces<AccessGrantView>()
            .ProducesFailures(
                AccessGrantFailureCodes.ValidationErrorReasonEmpty,
                AccessGrantFailureCodes.ValidationErrorReasonTooLong,
                AccessGrantFailureCodes.NotFound,
                TeamFailureCodes.TeamNotFound,
                AccessGrantFailureCodes.InvalidStateTransition);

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
            .RequireAuthorization(policy => policy.RequireRole(Members))
            .WithName("AmendAccessGrant")
            .WithSummary("申請變更授權")
            .WithDescription("限使用方團隊管理者。只適用沒有待審變更的 `Active` 授權；核准前原內容繼續有效。")
            .WithTags("存取授權")
            .Produces<AccessGrantView>()
            .ProducesFailures(
                AccessGrantFailureCodes.ValidationErrorScopesEmpty,
                AccessGrantFailureCodes.ValidationErrorScopesTooMany,
                AccessGrantFailureCodes.ValidationErrorScopesUnchanged,
                AccessGrantFailureCodes.ScopeNotOwnedByProvider,
                AccessGrantFailureCodes.NotFound,
                TeamFailureCodes.TeamNotFound,
                AccessGrantFailureCodes.InvalidStateTransition);
    }

    private static IResult Respond(Result<AccessGrantView, Failure> result, HttpContext httpContext)
        => result.IsFailure ? ApiProblem.FromFailure(result.Error, httpContext) : Results.Ok(result.Value);
}
