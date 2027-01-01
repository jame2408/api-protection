using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Signatures;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.ValidateKey;

/// <summary>
/// Data Plane validation trigger — api-spec.md §4.1 <c>POST /api/internal/v1/validate-key</c>.
/// 本端點放在 KeyLifecycle，直接查金鑰主表；沒有另建投影或 Validation BC，漏斗在本系統側執行
/// （ADR-029）。
/// </summary>
public static class ValidateKeyEndpoint
{
    public const string Route = "/api/internal/v1/validate-key";

    public record Request(
        [property: Description("完整金鑰（Bearer 金鑰）；與 signature 二擇一")]
        string? ApiKey,
        [property: Description("呼叫端來源 IP，用於比對金鑰的 IP 白名單")]
        string SourceIp,
        [property: Description("被呼叫的資源需要的 scope，完全相符比對")]
        string RequestedScope,
        [property: Description("這個 Gateway 服務的環境，由 Gateway 自己的設定決定，區分大小寫")]
        [property: AllowedValues("Sandbox", "Production")]
        string Environment,
        [property: Description("Gateway 的請求追蹤 ID")]
        string? RequestId,
        [property: Description("簽章請求的事實（Signature 金鑰）；與 apiKey 二擇一")]
        SignatureRequest? Signature = null);

    /// <summary>What the gateway observed of the signed request (api-spec.md §4.1).</summary>
    public record SignatureRequest(
        [property: Description("HTTP 方法，原樣，區分大小寫"), Required]
        string? Method,
        [property: Description("使用方對外看到的主機名稱（非預設埠要帶），不是改寫後的上游位址。只支援 https；比對前轉小寫並去掉 :443"), Required]
        string? Authority,
        [property: Description("原始、未解碼的路徑；空值視為 /")]
        string? Path,
        [property: Description("原始、未解碼、含開頭 ? 的查詢字串；null、空字串、? 都代表沒有")]
        string? Query,
        [property: Description("請求的 Content-Type；有內容時必填")]
        string? ContentType,
        [property: Description("請求的 Content-Digest；有內容時必填")]
        string? ContentDigest,
        [property: Description("Gateway 對實際收到的內容計算的 SHA-256（Base64），無內容即空字串的雜湊；不得抄 header")]
        [property: Required]
        string? BodySha256,
        [property: Description("Signature-Input 欄位值"), Required, MaxLength(4096)]
        string? SignatureInput,
        [property: Description("Signature 欄位值"), Required, MaxLength(4096)]
        string? Signature);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            Route,
            async (
                Request request,
                IValidateKeyHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                // 缺欄位是呼叫端（Gateway）的錯，不是對金鑰的判定，走一般錯誤信封。
                var command = ToCommand(request);
                if (command.IsFailure)
                    return ApiProblem.FromFailure(command.Error, httpContext);

                var result = await handler.HandleAsync(command.Value, cancel);

                if (result.IsFailure)
                {
                    // 2026-07-26 裁決：失敗回應為 HTTP 200 ＋扁平 body（不是本 BC 其餘端點共用的
                    // RFC 9457 ApiProblem 信封），也不是把 httpStatusHint 當傳輸層狀態碼。
                    // `httpStatusHint` 這個欄位存在的意義就是「讓 Gateway 決定回 401 還是 403」
                    // （api-spec.md §4.1「Gateway 根據 httpStatusHint 直接回傳對應的 HTTP Status
                    // 給客戶端」）；若傳輸層狀態已經帶了它，該欄位即為冗餘。本端點是內部 RPC，
                    // 「呼叫成功、答案是否定」即 200 —— Gateway 才是真正面向外部客戶端回應狀態
                    // 碼的一方。
                    var httpStatusHint = ValidateKeyFailureMapping.Resolve(result.Error.Code);

                    return Results.Ok(new ValidateKeyFailureResponse(
                        Valid: false,
                        ErrorCode: result.Error.Code,
                        HttpStatusHint: httpStatusHint));
                }

                return Results.Ok(result.Value);
            })
            // Internal Data Plane endpoint（Gateway → 系統）。api-spec.md §4 寫的是
            // mTLS／Internal Service Token；本 repo 目前以機器角色 JWT 作為內部呼叫者的既有
            // 替代（ADR-024），鏡射 LockKeyEndpoint.Map 先例。
            .RequireAuthorization(policy => policy.RequireRole(MachineRoles.KeyValidator, MachineRoles.LegacySystem))
            .WithName("ValidateKey")
            .WithSummary("驗證金鑰")
            .WithDescription(
                "Gateway 每次收到 API 請求時呼叫。判定結果不論通過與否都是 HTTP 200；400 表示呼叫本身有誤。"
                + "`apiKey` 與 `signature` 恰好給一個。`requestedScope` 必須對應實際被呼叫的資源，且路徑解讀要與上游一致。"
                + "`cacheable` 為 `false` 時不得快取結果。限流與配額依 `rateLimitConfig` 由 Gateway 執行。"
                + "檢查順序：身分（格式與雜湊，或簽章）、租戶、撤銷與到期、狀態、環境、IP、scope、簽章要求。")
            .WithTags("金鑰驗證")
            .Produces<ValidateKeyResponse>()
            .ProducesVerdicts(typeof(ValidateKeyFailureResponse), ValidateKeyFailureMapping.All)
            .ProducesFailures(
                ValidateKeyRequestFailureCodes.ValidationErrorRequiredField,
                ValidateKeyRequestFailureCodes.ValidationErrorEnvironmentInvalid,
                ValidateKeyRequestFailureCodes.ValidationErrorCredentialAmbiguous,
                ValidateKeyRequestFailureCodes.ValidationErrorBodyHashInvalid,
                ValidateKeyRequestFailureCodes.ValidationErrorQueryInvalid);
    }

    private static Result<ValidateKeyCommand, Failure> ToCommand(Request request)
    {
        var hasKey = !string.IsNullOrWhiteSpace(request.ApiKey);
        if (string.IsNullOrWhiteSpace(request.SourceIp)
            || string.IsNullOrWhiteSpace(request.RequestedScope)
            || string.IsNullOrWhiteSpace(request.Environment)
            || (!hasKey && request.Signature is null))
        {
            return Missing();
        }

        if (!ApiKeyEnvironments.IsKnown(request.Environment))
            return FailureProvider.CreateFailure(ValidateKeyRequestFailureCodes.ValidationErrorEnvironmentInvalid);

        SignedRequestFacts? facts = null;
        if (request.Signature is { } signature)
        {
            if (request.ApiKey is not null)
                return FailureProvider.CreateFailure(ValidateKeyRequestFailureCodes.ValidationErrorCredentialAmbiguous);
            if (signature is not
                {
                    Method: { } method, Authority: { } authority, BodySha256: { } bodySha256,
                    SignatureInput: { } signatureInput, Signature: { } value
                })
            {
                return Missing();
            }

            var hash = new byte[SHA256.HashSizeInBytes];
            if (!Convert.TryFromBase64String(bodySha256, hash, out var written) || written != hash.Length)
                return FailureProvider.CreateFailure(ValidateKeyRequestFailureCodes.ValidationErrorBodyHashInvalid);
            // 沒有 ? 開頭代表 Gateway 組錯了欄位；替它補上只會掩蓋問題。
            if (!string.IsNullOrEmpty(signature.Query) && signature.Query[0] != '?')
                return FailureProvider.CreateFailure(ValidateKeyRequestFailureCodes.ValidationErrorQueryInvalid);

            facts = new SignedRequestFacts(
                method, authority, signature.Path, signature.Query, signature.ContentType, signature.ContentDigest,
                hash, signatureInput, value);
        }

        return new ValidateKeyCommand(
            hasKey ? request.ApiKey : null, request.SourceIp, request.RequestedScope, request.Environment,
            request.RequestId, facts);
    }

    private static Failure Missing()
        => FailureProvider.CreateFailure(ValidateKeyRequestFailureCodes.ValidationErrorRequiredField);
}
