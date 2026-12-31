using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Signatures;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.KeyLifecycle.ValidateKey;

/// <summary>
/// Executes the validation funnel (ADR-029 §1: the layers run inside this system process, not the
/// Gateway — this handler backs the funnel's sole trigger,
/// <c>POST /api/internal/v1/validate-key</c>). No tenantId scoping here
/// (unlike most KeyLifecycle handlers): the request carries none (api-spec.md §4.1 請求欄位表),
/// so the hash lookup is necessarily cross-tenant; tenantId is read off the matched key and
/// returned.
/// </summary>
public class ValidateKeyHandler(
    IKeyValidationReader reader,
    IApiKeyHasher hasher,
    IValidationTelemetry telemetry,
    ISignatureNonceStore nonces,
    SignatureMetrics metrics,
    ISecurityEventRecorder events,
    IOptions<SignatureValidationOptions> signatureOptions,
    TimeProvider clock
) : IValidateKeyHandler
{
    public async Task<Result<ValidateKeyResponse, Failure>> HandleAsync(
        ValidateKeyCommand command, CancellationToken cancel = default)
    {
        if (command.Signature is { } signed)
            return await ValidateSignedAsync(signed, command, cancel);

        // Layer 1（格式檢查）置於方法最前面：漏斗層序即成本序，
        // 前綴／長度／checksum 不需 I/O，能在雜湊運算與 DB 往返之前擋掉明顯不合法的輸入。
        if (command.ApiKey is null || !ApiKeyFormat.IsWellFormed(command.ApiKey))
        {
            return Rejected(command, FailureProvider.CreateFailure(ValidateKeyFailureCodes.KeyFormatInvalid));
        }

        // ADR-017 Rule 6(a) 的 KeyHash 唯一索引把等值查找收斂到 DB 層（至多一筆候選），
        // Rule 6(b) 又要求 FixedTimeEquals 恆定時間比較 —— 兩者不是二選一：索引負責「查找
        // 效率」，FixedTimeEquals 負責「相符判定的字面滿足」與防禦深度（即使未來出現繞過索引
        // 查找的呼叫路徑，比對本身仍是恆定時間）。禁止任何地方用 string == 比對雜湊。
        var computedHash = hasher.ComputeHash(command.ApiKey);
        var view = await reader.FindByHashAsync(computedHash, cancel);
        // 換 pepper 期間才有上一個：沒設時不多算雜湊、不多查。
        if (view is null && hasher.ComputePreviousHash(command.ApiKey) is { } previousHash)
        {
            computedHash = previousHash;
            view = await reader.FindByHashAsync(computedHash, cancel);
        }

        if (view is null || !view.Key.MatchesHash(computedHash))
        {
            return Rejected(command, FailureProvider.CreateFailure(ValidateKeyFailureCodes.KeyNotFound));
        }

        var apiKey = view.Key;
        var now = clock.GetUtcNow();
        var result = ValidateIdentifiedKey(view, command, now);

        // 查無金鑰時沒有 keyId 可歸屬，因此只記錄已識別金鑰的嘗試。
        Record(apiKey, command, now, result);

        return result.IsFailure ? Rejected(command, result.Error, apiKey) : result;
    }

    // 這些拒絕不代表金鑰有異常，計入失敗統計會自動鎖定仍在正常使用的金鑰：簽章要求是政策變更、
    // 租戶暫停是平台的決定、環境不符是 Gateway 的設定（設錯時每一把正常金鑰都會不符）。
    private static bool CountsAgainstTheKey(string failureCode) => failureCode is not (
        ValidateKeyFailureCodes.SignatureRequired
        or ValidateKeyFailureCodes.TenantSuspended
        or ValidateKeyFailureCodes.EnvironmentMismatch);

    private void Record(
        ApiKey apiKey, ValidateKeyCommand command, DateTimeOffset now, Result<ValidateKeyResponse, Failure> result)
    {
        if (result.IsFailure && !CountsAgainstTheKey(result.Error.Code))
            return;

        telemetry.Record(new ValidationAttempt(
            apiKey.Id, apiKey.TenantId, command.SourceIp, now, result.IsSuccess));
    }

    /// <summary>The signature path (ADR-037 §5): nothing about the key is revealed until it verifies.</summary>
    private async Task<Result<ValidateKeyResponse, Failure>> ValidateSignedAsync(
        SignedRequestFacts facts, ValidateKeyCommand command, CancellationToken cancel)
    {
        if (!SignatureProfile.TryParse(facts, out var signature))
            return SignatureRejected(command, "malformed");
        if (!IsAllowedAuthority(facts.Authority))
            return SignatureRejected(command, "authority_not_allowed");

        var view = await reader.FindByIdAsync(signature!.KeyId, cancel);
        var apiKey = view?.Key;
        var publicKey = apiKey is { CredentialType: CredentialType.Signature } ? apiKey.PublicKeySpki : null;
        // 不論 keyid 是否存在、時間是否有效都驗一次章：否則回應時間會透露哪些 keyid 是簽章金鑰。
        var verified = SignaturePublicKey.Verify(
            publicKey ?? SignaturePublicKey.Decoy, signature.SignatureBase, signature.Signature);
        if (view is null || apiKey is null || publicKey is null)
            return SignatureRejected(command, "unknown_key");

        var now = clock.GetUtcNow();
        if (!signature.IsCurrent(now.ToUnixTimeSeconds()))
            return SignatureRejected(command, "outside_window");
        if (!verified)
            return SignatureRejected(command, "bad_signature");

        // 抄到簽章的人就能換掉內容重送，所以這個失敗同樣不歸屬金鑰。
        if (signature.CoversContentDigest
            && !SignatureProfile.MatchesContentDigest(facts.ContentDigest, facts.BodySha256))
        {
            return Rejected(
                command, FailureProvider.CreateFailure(ValidateKeyFailureCodes.ContentDigestMismatch), apiKey);
        }

        // 驗過章的請求只能用一次，與後續檢查的結果無關：否則抄到一個被拒絕請求的人能在時間窗內
        // 反覆重送，把這把金鑰推到自動鎖定。寫在驗簽之後，沒有私鑰就灌不進資料。
        if (!await nonces.TryUseAsync(apiKey.Id, signature.Nonce, signature.NonceExpiresAt, cancel))
            return Rejected(
                command, FailureProvider.CreateFailure(ValidateKeyFailureCodes.SignatureReplayed), apiKey);

        var result = ValidateIdentifiedKey(view, command, now);
        Record(apiKey, command, now, result);

        return result.IsFailure ? Rejected(command, result.Error, apiKey) : result;
    }

    /// <summary>Logs a refused credential; a key is named only once it has been identified.</summary>
    private Failure Rejected(ValidateKeyCommand command, Failure failure, ApiKey? key = null)
    {
        events.Record(RejectionOf(SecurityEventTypes.ApiKeyRejected, command, failure.Code) with
        {
            KeyId = key?.Id,
            TenantId = key?.TenantId,
        });

        return failure;
    }

    private static SecurityEvent RejectionOf(string type, ValidateKeyCommand command, string reason) => new(type)
    {
        Reason = reason,
        // 呼叫端給的字串：同一來源的不同寫法要算在一起，不是位址的不記。
        SourceIp = SourceAddresses.Canonical(command.SourceIp),
        Method = "POST",
        Route = ValidateKeyEndpoint.Route,
    };

    private Failure SignatureRejected(ValidateKeyCommand command, string reason)
    {
        metrics.Rejected(reason);
        events.Record(RejectionOf(SecurityEventTypes.SignatureRejected, command, reason));
        return FailureProvider.CreateFailure(ValidateKeyFailureCodes.SignatureInvalid);
    }

    private bool IsAllowedAuthority(string authority)
    {
        var allowed = signatureOptions.Value.AllowedAuthorities;

        // 設定值與請求用同一套正規化；寫錯的設定項目不會比中任何請求。
        return allowed.Length == 0
            || allowed.Select(SignatureProfile.NormalizeAuthority)
                .Contains(SignatureProfile.NormalizeAuthority(authority), StringComparer.Ordinal);
    }

    private static Result<ValidateKeyResponse, Failure> ValidateIdentifiedKey(
        KeyValidationView view, ValidateKeyCommand command, DateTimeOffset now)
    {
        var apiKey = view.Key;

        // 暫停的租戶整個停用，先於金鑰本身的任何判定。
        if (view.TenantBlocked)
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.TenantSuspended);
        }

        // Layer 2（狀態檢查）。層號不等於執行順序：查不到金鑰就無狀態可查，故排在 Layer 4 之後。
        if (apiKey.Status == ApiKeyStatus.Revoked)
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.KeyRevoked);
        }

        // 日期述詞與狀態並列：到期掃描是非同步 job，正確性不得依賴它已經跑過。
        if (apiKey.Status == ApiKeyStatus.Expired || apiKey.ExpiresAt <= now)
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.KeyExpired);
        }

        // GraceDeadline 為 null 時比較恆為 false，即視為仍在寬限期內。
        if (apiKey.Status == ApiKeyStatus.Rotating && apiKey.GraceDeadline <= now)
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.KeyRevoked);
        }

        if (apiKey.Status is not (ApiKeyStatus.Active or ApiKeyStatus.Rotating))
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.KeyInactive);
        }

        // Gateway 只能放行自己那個環境的金鑰（ADR-058）。
        if (!string.Equals(apiKey.Environment, command.Environment, StringComparison.Ordinal))
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.EnvironmentMismatch);
        }

        // Layer 3（IP 白名單）。每把金鑰都應有 policy；查無屬資料異常，fail-closed 拒絕，
        // 不當成「無限制」放行。
        if (view.Policy is not { } policy || !policy.AllowsSourceIp(command.SourceIp))
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.IpNotAllowed);
        }

        // Layer 5（權限檢查）：完全相符，不做萬用字元或前綴展開。
        if (!apiKey.Scopes.Contains(command.RequestedScope, StringComparer.Ordinal))
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.ScopeInsufficient);
        }

        // 事後開啟簽章要求時，既有的 Bearer 金鑰在這裡立即失效（ADR-037 §2）。
        if (apiKey.CredentialType == CredentialType.Bearer && view.SignatureRequired)
        {
            return FailureProvider.CreateFailure(ValidateKeyFailureCodes.SignatureRequired);
        }

        return new ValidateKeyResponse(
            Valid: true,
            KeyId: apiKey.Id,
            TenantId: apiKey.TenantId,
            ConsumerId: apiKey.ConsumerId,
            Environment: apiKey.Environment,
            Scopes: apiKey.Scopes,
            RateLimitConfig: policy.RateLimit,
            Cacheable: apiKey.CredentialType == CredentialType.Bearer);
    }
}
