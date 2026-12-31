namespace ApiKeyManagement.KeyLifecycle.ValidateKey;

public static class ValidateKeyFailureCodes
{
    // Wire value matches api-spec.md §4.1 錯誤碼表 KEY_NOT_FOUND row (Layer 4: 雜湊驗證) — hash
    // miss and hash mismatch share this code on purpose (不區分「不存在」與「錯誤」以防列舉).
    public const string KeyNotFound = "KEY_NOT_FOUND";

    // Wire value matches api-spec.md §4.1 錯誤碼表 KEY_FORMAT_INVALID row (Layer 1: 格式檢查).
    public const string KeyFormatInvalid = "KEY_FORMAT_INVALID";

    // api-spec.md §4.1 KEY_INACTIVE（Layer 2）：非 Active／Rotating。
    public const string KeyInactive = "KEY_INACTIVE";

    // api-spec.md §4.1 KEY_EXPIRED（Layer 2）。
    public const string KeyExpired = "KEY_EXPIRED";

    // api-spec.md §4.1 KEY_REVOKED（Layer 2）。
    public const string KeyRevoked = "KEY_REVOKED";

    // api-spec.md §4.1 IP_NOT_ALLOWED（Layer 3）。
    public const string IpNotAllowed = "IP_NOT_ALLOWED";

    // api-spec.md §4.1 SCOPE_INSUFFICIENT（Layer 5）。
    public const string ScopeInsufficient = "SCOPE_INSUFFICIENT";

    // ADR-037 §2：Bearer 金鑰持有需要簽章的 scope。
    public const string SignatureRequired = "SIGNATURE_REQUIRED";

    // 驗簽通過前的任何失敗都是這一個碼，含金鑰不存在（ADR-037 §5）。
    public const string SignatureInvalid = "SIGNATURE_INVALID";

    // 只在簽章通過後回報：此時呼叫端持有私鑰，區分原因不會幫助探測。
    public const string ContentDigestMismatch = "CONTENT_DIGEST_MISMATCH";

    public const string SignatureReplayed = "SIGNATURE_REPLAYED";

    // 暫停中的租戶（平台設定 suspendedTenantBlocksKeys）；不計入金鑰的失敗指標。
    public const string TenantSuspended = "TENANT_SUSPENDED";

    // ADR-058：金鑰的環境與 Gateway 的環境不同；不計入金鑰的失敗指標。
    public const string EnvironmentMismatch = "ENVIRONMENT_MISMATCH";

    // errorCode → httpStatusHint 的映射見 ValidateKeyFailureMapping，不在此類——「宣告即映射」：
    // 本類新增一個碼時，該映射須在同一 commit 補上對應一列（理由見該檔註解），此類本身只負責
    // 常數宣告，避免裸字串散落（exceptions.rule.md）。
}
