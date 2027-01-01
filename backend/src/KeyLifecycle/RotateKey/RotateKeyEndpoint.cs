using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Xml;
using ApiKeyManagement.KeyLifecycle.CreateApiKey;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.RotateKey;

public static class RotateKeyEndpoint
{
    public const string Route = "/api/v1/tenants/{tenantId}/keys/{keyId}/rotate";

    // gracePeriod is an ISO 8601 duration string (e.g. "PT24H") per api-spec.md §3.2.4 —
    // System.Text.Json has no built-in Duration converter, so it's parsed at the boundary via
    // XmlConvert.ToTimeSpan().
    public record Request(
        [property: Description("新舊金鑰並行的時間，ISO 8601 Duration（例如 PT24H）；省略為 24 小時，上限是平台設定")]
        string? GracePeriod,
        [property: Description("存取授權 ID，省略時沿用原金鑰的。金鑰的所有 scope 都要在授權內")]
        Guid? GrantId = null,
        [property: Description("Signature 金鑰必填新的公鑰（P-384 SPKI PEM），不可沿用舊的；Bearer 金鑰不可帶")]
        [property: MaxLength(1024)]
        string? PublicKey = null);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            Route,
            async (
                string tenantId,
                Guid keyId,
                Request request,
                IRotateKeyHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                if (!TryParseDuration(request.GracePeriod, out var gracePeriod))
                {
                    return ApiProblem.FromFailure(
                        FailureProvider.CreateFailure(RotateKeyFailureCodes.ValidationErrorGracePeriodInvalid),
                        httpContext);
                }

                var command = new RotateKeyCommand(
                    TenantId: tenantId,
                    KeyId: keyId,
                    GracePeriod: gracePeriod,
                    ActorConsumerId: httpContext.User.RestrictedConsumerId(),
                    GrantId: request.GrantId,
                    PublicKey: request.PublicKey,
                    ByAgent: httpContext.User.IsAgent());

                var result = await handler.HandleAsync(command, cancel);

                if (result.IsFailure)
                {
                    // RFC 9457 Problem Details; status/title/type mapping is registered via FailureStatusMap (api-spec.md §2.2).
                    return ApiProblem.FromFailure(result.Error, httpContext);
                }

                return Results.Ok(result.Value);
            })
            // api-spec.md §3.2.4: TenantAdmin, Consumer（限自身金鑰）. The role
            // half is enforced here (RequireRole), red-driven by "操作者無輪替權限 — 拒絕輪替"
            // (defect-repro, security review 9e0e432). The ownership half ("限自身金鑰") is
            // enforced in RotateKeyHandler (ActorConsumerId guard), red-driven by
            // "Consumer 輪替非自身金鑰 — 拒絕" (defect-repro companion scenario).
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin"))
            .AllowAgents()
            .WithName("RotateKey")
            .WithSummary("輪替金鑰")
            .WithDescription(
                "產生一把新金鑰取代未到期的 `Active` 舊金鑰。寬限期內兩把都能用，寬限期滿舊金鑰撤銷。"
                + "同一 Consumer 與環境同時只能有一把輪替中。IP 白名單與速率限制複製到新金鑰。"
                + "新金鑰沿用原到期日，輪替不會延長效期。`newKey.rawKey` 只出現這一次。Consumer 只能輪替自己的金鑰。")
            .WithTags("金鑰")
            .Produces<RotateKeyResponse>()
            .ProducesFailures(
                ApiKeyFailureCodes.AgentSandboxOnly,
                ApiKeyFailureCodes.AgentSignatureKeyOnly,
                RotateKeyFailureCodes.ValidationErrorGracePeriodInvalid,
                RotateKeyFailureCodes.KeyNotFound,
                RotateKeyFailureCodes.Forbidden,
                ConsumerValidationFailureCodes.TenantNotFound,
                ConsumerValidationFailureCodes.ConsumerNotFound,
                ConsumerValidationFailureCodes.TenantSuspended,
                RotateKeyFailureCodes.InvalidStateTransition,
                RotateKeyFailureCodes.KeyAlreadyExpired,
                RotateKeyFailureCodes.RotationInProgress,
                CreateApiKeyFailureCodes.ScopeNotFound,
                AccessGrantValidationFailureCodes.GrantNotFound,
                AccessGrantValidationFailureCodes.GrantNotActive,
                AccessGrantValidationFailureCodes.ScopeNotGranted,
                ApiKeyFailureCodes.SignatureRequiredByScope,
                ApiKeyFailureCodes.ValidationErrorPublicKeyInvalid,
                ApiKeyFailureCodes.ValidationErrorPublicKeyUnexpected,
                ApiKeyFailureCodes.PublicKeyAlreadyRegistered,
                AccessPolicyFailureCodes.SourcePolicyNotFound);
    }

    private static bool TryParseDuration(string? text, out TimeSpan? duration)
    {
        duration = null;
        if (text is null)
            return true;

        try
        {
            duration = XmlConvert.ToTimeSpan(text);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            return false;
        }
    }
}
