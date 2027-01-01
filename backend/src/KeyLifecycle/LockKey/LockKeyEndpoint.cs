using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.LockKey;

public static class LockKeyEndpoint
{
    public const string Route = "/internal/keys/{keyId}/lock";

    public record Request(
        [property: Description("金鑰所屬租戶")]
        string TenantId,
        [property: Description("觸發鎖定的偵測規則識別碼"), MaxLength(200)]
        string RuleId,
        [property: Description("異常嚴重程度；原樣記錄，不驗證")]
        string Severity,
        [property: Description("鎖定原因"), MaxLength(1000)]
        string Reason,
        [property: Description("偵測到異常的時間")]
        DateTimeOffset DetectedAt,
        [property: Description("佐證資料，格式不限，序列化後上限 16 KiB")]
        JsonElement Evidence);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            Route,
            async (
                Guid keyId,
                Request request,
                ILockKeyHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new LockKeyCommand(
                    TenantId: request.TenantId,
                    KeyId: keyId,
                    RuleId: request.RuleId,
                    Severity: request.Severity,
                    Reason: request.Reason,
                    DetectedAt: request.DetectedAt,
                    Evidence: request.Evidence);

                var result = await handler.HandleAsync(command, cancel);

                if (result.IsFailure)
                {
                    // RFC 9457 Problem Details; status/title/type mapping is registered via FailureStatusMap (api-spec.md §2.2).
                    return ApiProblem.FromFailure(result.Error, httpContext);
                }

                return Results.Ok(result.Value);
            })
            // Internal endpoint (Monitoring BC service-to-service call, I6) — not exposed
            // externally, unlike Scanner's AllowAnonymous precedent
            // (RevokeLeakedKeysEndpoint.Map). Decided 2026-07-12 ("非 System 角色嘗試鎖定"
            // scenario): the machine-only restriction is expressed as an endpoint-level role
            // policy (403 FORBIDDEN via ProblemAuthorizationResultHandler), not a handler actor
            // guard — unlike SuspendKey, there is no in-handler "System rejected" contract this
            // endpoint needs to protect, so the rejection can live entirely at the auth layer.
            // mTLS / Internal Service Token hardening is tracked by ADR-024 and out of scope here.
            .RequireAuthorization(policy => policy.RequireRole(MachineRoles.KeyLocker, MachineRoles.LegacySystem))
            .WithName("LockKey")
            .WithSummary("鎖定異常金鑰")
            .WithDescription(
                "給外部偵測系統。只能鎖定 `Active` 的金鑰。"
                + "`KEY_ROTATING` 表示金鑰在輪替寬限期內、仍可使用，沒有被鎖定，需要人工撤銷。")
            .WithTags("偵測與洩漏處理")
            .Produces<LockKeyResponse>()
            .ProducesFailures(
                LockKeyFailureCodes.ValidationErrorRequiredField,
                LockKeyFailureCodes.ValidationErrorRuleIdTooLong,
                LockKeyFailureCodes.ValidationErrorReasonTooLong,
                LockKeyFailureCodes.ValidationErrorEvidenceTooLarge,
                LockKeyFailureCodes.KeyNotFound,
                LockKeyFailureCodes.KeyRotating,
                LockKeyFailureCodes.InvalidStateTransition);
    }
}
