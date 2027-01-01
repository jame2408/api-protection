using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.RevokeLeakedKeys;

public static class RevokeLeakedKeysEndpoint
{
    public const string Route = "/internal/security/leaked-keys";

    public record Request(
        [property: Description("偵測到的金鑰前綴（apk_{租戶段}_{環境}）；沒有 apiKey 時必填")]
        string? Prefix,
        [property: Description("完整金鑰；有值時忽略 prefix，只撤銷這一把。本系統不記錄它。掃描用正規式：apk_[a-z0-9]{0,12}_[a-z]{1,4}_[0-9a-f]{40}_[0-9a-f]{4}")]
        string? ApiKey = null);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            Route,
            async (
                Request request,
                IRevokeLeakedKeysHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new RevokeLeakedKeysCommand(
                    KeyPrefix: request.Prefix,
                    ApiKey: request.ApiKey,
                    RevokedBy: new Actor(ActorType.System, "secret-scanner", "Secret Scanner"));

                var result = await handler.HandleAsync(command, cancel);

                if (result.IsFailure)
                {
                    // RFC 9457 Problem Details; status/title/type mapping is registered via FailureStatusMap (api-spec.md §2.2).
                    return ApiProblem.FromFailure(result.Error, httpContext);
                }

                return Results.Ok(result.Value);
            })
            // Internal service-to-service endpoint (api-spec.md §3.2.9): the scanner authenticates
            // with a LeakReporter token, the same stand-in for mTLS as LockKeyEndpoint (ADR-024).
            .RequireAuthorization(policy => policy.RequireRole(MachineRoles.LeakReporter, MachineRoles.LegacySystem))
            .WithName("RevokeLeakedKeys")
            .WithSummary("回報外洩金鑰並撤銷")
            .WithDescription(
                "給洩漏掃描工具。撤銷符合的金鑰並通知；沒有符合的回空陣列。"
                + "前綴的金鑰分屬多個租戶時一把都不撤銷（`LEAKED_PREFIX_AMBIGUOUS`），請改帶完整金鑰 `apiKey` 重送。")
            .WithTags("偵測與洩漏處理")
            .Produces<RevokeLeakedKeysResponse>()
            .ProducesFailures(
                RevokeLeakedKeysFailureCodes.ValidationErrorIdentifierRequired,
                RevokeLeakedKeysFailureCodes.ValidationErrorApiKeyFormat,
                RevokeLeakedKeysFailureCodes.LeakedPrefixAmbiguous);
    }
}
