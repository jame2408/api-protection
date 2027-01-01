using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.CreateApiKey;

public static class CreateApiKeyEndpoint
{
    public record Request(
        [property: Description("金鑰名稱；同一 Consumer 與環境內不可重複"), MaxLength(200)]
        string Name,
        [property: Description("金鑰用在哪個環境，區分大小寫"), AllowedValues("Sandbox", "Production")]
        string Environment,
        [property: Description("至少一個，須是 GET /api/v1/scopes 列出的名稱"), MinLength(1), MaxLength(100)]
        IReadOnlyList<string> Scopes,
        [property: Description("到期時間，須在未來且不超過該環境的最長效期（GET /api/v1/key-policy）")]
        DateTimeOffset ExpiresAt,
        [property: Description("存取授權 ID。任一 scope 屬於別的團隊時必填，且所有 scope 都要在授權內")]
        Guid? GrantId = null,
        [property: Description("建立後不可改。省略時：任一 scope 需要簽章則為 Signature，否則 Bearer")]
        CredentialType? CredentialType = null,
        [property: Description("Signature 金鑰必填、Bearer 金鑰不可帶：P-384 公鑰的 SPKI PEM，只收未壓縮點。同一租戶登記過的公鑰（含已撤銷）不能再用"), MaxLength(1024)]
        string? PublicKey = null
    );

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/consumers/{consumerId}/keys",
            async (
                string tenantId,
                string consumerId,
                Request request,
                ICreateApiKeyHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new CreateApiKeyCommand(
                    TenantId: tenantId,
                    ConsumerId: consumerId,
                    Name: request.Name,
                    Environment: request.Environment,
                    Scopes: request.Scopes,
                    ExpiresAt: request.ExpiresAt,
                    GrantId: request.GrantId,
                    CredentialType: request.CredentialType,
                    PublicKey: request.PublicKey,
                    ByAgent: httpContext.User.IsAgent());

                var result = await handler.HandleAsync(command, cancel);

                if (result.IsFailure)
                {
                    // RFC 9457 Problem Details; status/title/type mapping is registered via FailureStatusMap (api-spec.md §2.2).
                    return ApiProblem.FromFailure(result.Error, httpContext);
                }

                return Results.Created(
                    $"/api/v1/tenants/{tenantId}/consumers/{consumerId}/keys/{result.Value.KeyId}",
                    result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin"))
            .AllowAgents()
            .WithName("CreateApiKey")
            .WithSummary("建立金鑰")
            .WithDescription(
                "為 Consumer 建立 API 金鑰。`Bearer` 金鑰的完整內容 `rawKey` 只在這次回應出現一次，之後查不到，請立即安全保存。"
                + "`Signature` 金鑰要附公鑰，回應沒有 `rawKey`。每個 Consumer 每個環境最多 10 把啟用中的金鑰。Consumer 只能替自己建立。")
            .WithTags("金鑰")
            .Produces<CreateApiKeyResponse>(StatusCodes.Status201Created)
            .ProducesFailures(
                ConsumerValidationFailureCodes.TenantNotFound,
                ConsumerValidationFailureCodes.ConsumerNotFound,
                ConsumerValidationFailureCodes.TenantSuspended,
                CreateApiKeyFailureCodes.ValidationErrorNameInvalid,
                CreateApiKeyFailureCodes.ValidationErrorEnvironmentInvalid,
                CreateApiKeyFailureCodes.ValidationErrorScopesEmpty,
                ApiKeyFailureCodes.ValidationErrorScopesTooMany,
                CreateApiKeyFailureCodes.ValidationErrorExpiresAtPast,
                ApiKeyFailureCodes.ValidationErrorPublicKeyInvalid,
                ApiKeyFailureCodes.ValidationErrorPublicKeyUnexpected,
                CreateApiKeyFailureCodes.KeyLimitExceeded,
                CreateApiKeyFailureCodes.KeyNameDuplicate,
                CreateApiKeyFailureCodes.ScopeNotFound,
                CreateApiKeyFailureCodes.ExpiresAtExceedsMax,
                AccessGrantValidationFailureCodes.GrantNotFound,
                AccessGrantValidationFailureCodes.GrantNotActive,
                AccessGrantValidationFailureCodes.ScopeNotGranted,
                ApiKeyFailureCodes.AgentSandboxOnly,
                ApiKeyFailureCodes.AgentSignatureKeyOnly,
                ApiKeyFailureCodes.SignatureRequiredByScope,
                ApiKeyFailureCodes.PublicKeyAlreadyRegistered);
    }
}
