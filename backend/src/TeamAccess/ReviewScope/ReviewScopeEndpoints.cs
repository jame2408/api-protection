using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TeamAccess.RegisterScope;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.ReviewScope;

public static class ReviewScopeEndpoints
{
    public record ApproveRequest(
        [property: Description("是否只能發給 Signature 金鑰")]
        bool? RequiresSignature);

    public record RejectRequest(
        [property: Description("拒絕原因"), Required, MaxLength(InputLimits.MaxTextLength)]
        string? Reason);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/admin/scopes/{scope}/approve",
            async (
                string scope,
                // body 可整個省略。
                ApproveRequest? request,
                IApproveScopeHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new ApproveScopeCommand(scope, request?.RequiresSignature);
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"))
            .WithName("ApproveScope")
            .WithSummary("核可 scope")
            .WithDescription(
                "適用 `Pending` 與 `Disabled`。body 可省略；省略 `requiresSignature` 時，"
                + "`Pending` 視為要求簽章，`Disabled` 沿用原設定。重新開放 `Disabled` 的 scope 後它沒有擁有者，所有租戶都能用。")
            .WithTags("Scope")
            .Produces<ScopeOwnerResponse>()
            .ProducesFailures(
                TeamFailureCodes.ScopeNotFound,
                TeamFailureCodes.TeamNotFound,
                TeamFailureCodes.ScopeInvalidStateTransition);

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
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"))
            .WithName("RejectScope")
            .WithSummary("拒絕 scope")
            .WithDescription("只適用 `Pending`。該 scope 會刪除，名稱可以再登錄。")
            .WithTags("Scope")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesFailures(
                AccessGrantFailureCodes.ValidationErrorReasonEmpty,
                AccessGrantFailureCodes.ValidationErrorReasonTooLong,
                TeamFailureCodes.ScopeNotFound,
                TeamFailureCodes.TeamNotFound,
                TeamFailureCodes.ScopeInvalidStateTransition);
    }
}
