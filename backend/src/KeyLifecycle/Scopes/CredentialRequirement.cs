using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Signatures;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Scopes;

/// <summary>The credential a new key gets; a public key only for signature keys.</summary>
public record NewCredential(CredentialType Type, byte[]? Spki = null, string? Thumbprint = null);

/// <summary>Decides and validates the credential of a key about to be issued (ADR-037 §1, §2).</summary>
public class CredentialRequirement(IScopeRegistry scopeRegistry, IApiKeyRepository keys)
{
    /// <param name="requested">Null lets the scopes decide.</param>
    public async Task<Result<NewCredential, Failure>> ResolveAsync(
        string tenantId, CredentialType? requested, string? publicKey, IReadOnlyList<string> scopes,
        CancellationToken cancel = default)
    {
        var required = await scopeRegistry.AnyRequiresSignatureAsync(scopes, cancel);
        var type = requested ?? (required ? CredentialType.Signature : CredentialType.Bearer);
        if (type == CredentialType.Bearer)
        {
            if (required)
                return FailureProvider.CreateFailure(ApiKeyFailureCodes.SignatureRequiredByScope);
            // 默默忽略公鑰會讓使用方以為自己拿到的是簽章金鑰。
            if (publicKey is not null)
                return FailureProvider.CreateFailure(ApiKeyFailureCodes.ValidationErrorPublicKeyUnexpected);

            return new NewCredential(type);
        }

        if (!SignaturePublicKey.TryParse(publicKey, out var spki, out var thumbprint))
            return FailureProvider.CreateFailure(ApiKeyFailureCodes.ValidationErrorPublicKeyInvalid);

        // 租戶內唯一、含已撤銷者，也擋下輪替沿用舊公鑰。並行登記由唯一索引把關。
        // 不跨租戶：拒絕會讓一個租戶得知別人登記過什麼；keyid 在簽章內，同一公鑰不會混淆金鑰。
        if (await keys.ExistsThumbprintAsync(tenantId, thumbprint, cancel))
            return FailureProvider.CreateFailure(ApiKeyFailureCodes.PublicKeyAlreadyRegistered);

        return new NewCredential(type, spki, thumbprint);
    }
}
