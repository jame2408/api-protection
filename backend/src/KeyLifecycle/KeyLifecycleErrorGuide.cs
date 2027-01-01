using ApiKeyManagement.KeyLifecycle.CreateApiKey;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.LockKey;
using ApiKeyManagement.KeyLifecycle.ResumeKey;
using ApiKeyManagement.KeyLifecycle.RevokeLeakedKeys;
using ApiKeyManagement.KeyLifecycle.RotateKey;
using ApiKeyManagement.KeyLifecycle.Settings;
using ApiKeyManagement.KeyLifecycle.SuspendKey;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using static ApiKeyManagement.SharedWeb.RetryAdvice;

namespace ApiKeyManagement.KeyLifecycle;

internal static class KeyLifecycleErrorGuide
{
    public static readonly ErrorGuide Instance = new(new Dictionary<string, ErrorExplanation>
    {
        // validate-key 的判定。
        [ValidateKeyFailureCodes.KeyNotFound] = new(Never,
            "沒有這把金鑰。",
            "確認使用完整且正確的金鑰，且 Gateway 呼叫的是簽發它的那套系統。"
            + "很多原本正常的金鑰同時出現時，請平台檢查 pepper 設定。"),
        [ValidateKeyFailureCodes.KeyFormatInvalid] = new(FixInput,
            "不是本系統的金鑰格式（前綴、長度或校驗碼不符），常見原因是複製不完整。",
            "改送完整的原始金鑰。"),
        [ValidateKeyFailureCodes.KeyInactive] = new(Never,
            "金鑰暫停或鎖定中。",
            "查金鑰狀態；經恢復或解鎖後才能再用。"),
        [ValidateKeyFailureCodes.KeyExpired] = new(Never,
            "金鑰已到期。",
            "建立新金鑰。"),
        [ValidateKeyFailureCodes.KeyRevoked] = new(Never,
            "金鑰已撤銷，或輪替寬限期已滿。",
            "改用新金鑰。"),
        [ValidateKeyFailureCodes.IpNotAllowed] = new(Never,
            "`sourceIp` 不在金鑰的 IP 白名單內。",
            "確認 Gateway 送的是使用方的實際來源 IP；要放行就更新白名單。"),
        [ValidateKeyFailureCodes.ScopeInsufficient] = new(Never,
            "金鑰沒有 `requestedScope`。",
            "改用含該 scope 的金鑰；Gateway 確認 scope 與資源的對應。"),
        [ValidateKeyFailureCodes.SignatureRequired] = new(Never,
            "金鑰持有需要簽章的 scope，卻以 Bearer 方式使用。",
            "另建 `Signature` 金鑰，改用簽章請求。"),
        [ValidateKeyFailureCodes.SignatureInvalid] = new(ReSign,
            "簽章未通過：格式或必簽元件不符、`authority` 不允許、`keyid` 不是簽章金鑰、"
            + "`created` 超出時間窗（過去 300 秒到未來 60 秒）、已過 `expires`，或驗章失敗。",
            "檢查 `keyid`、簽章元件與主機時鐘後重新簽章。"),
        [ValidateKeyFailureCodes.ContentDigestMismatch] = new(ReSign,
            "`Content-Digest` 與 Gateway 收到內容的 SHA-256 不同。",
            "以實際送出的位元組計算摘要，重新簽章。"),
        [ValidateKeyFailureCodes.SignatureReplayed] = new(ReSign,
            "這個簽章用過了；通過驗簽的簽章只能送一次。",
            "用新的 `nonce` 與 `created` 重新簽章。"),
        [ValidateKeyFailureCodes.EnvironmentMismatch] = new(Never,
            "金鑰的環境與 Gateway 的 `environment` 不同。",
            "改用該環境的金鑰；Gateway 確認自己的環境設定。"),

        [ValidateKeyRequestFailureCodes.ValidationErrorRequiredField] = new(FixInput,
            "缺少必要欄位。",
            "依端點結構補齊後重送。"),
        [CreateApiKeyFailureCodes.ValidationErrorEnvironmentInvalid] = new(FixInput,
            "`environment` 不是 `Sandbox` 或 `Production`（區分大小寫）。",
            "改用這兩個值之一。"),
        [ValidateKeyRequestFailureCodes.ValidationErrorCredentialAmbiguous] = new(FixInput,
            "同時送了 `apiKey` 與 `signature`。",
            "只保留一個。"),
        [ValidateKeyRequestFailureCodes.ValidationErrorBodyHashInvalid] = new(FixInput,
            "`signature.bodySha256` 不是 SHA-256 的 Base64。",
            "送內容的 SHA-256（32 bytes）Base64。"),
        [ValidateKeyRequestFailureCodes.ValidationErrorQueryInvalid] = new(FixInput,
            "`signature.query` 非空但不是以 `?` 開頭。",
            "送原始查詢字串，含開頭的 `?`。"),

        [CreateApiKeyFailureCodes.KeyLimitExceeded] = new(ReloadFirst,
            "同一 Consumer 與環境的 `Active` 金鑰已達 10 把。",
            "列出金鑰，撤銷不用的之後再建立。"),
        [CreateApiKeyFailureCodes.KeyNameDuplicate] = new(FixInput,
            "同一 Consumer 與環境已有同名金鑰（含已撤銷、到期的）。",
            "換一個名稱。"),
        [CreateApiKeyFailureCodes.ScopeNotFound] = new(FixInput,
            "有 scope 不存在、未核准或已停用。",
            "用 scope 清單確認名稱；輪替時原金鑰的 scope 已停用則改建新金鑰。"),
        [ApiKeyFailureCodes.ExpiresAtExceedsMax] = new(FixInput,
            "`expiresAt` 超過該環境的最長效期。",
            "查 `GET /api/v1/key-policy` 後提早到期時間。"),
        [ApiKeyFailureCodes.ValidationErrorExpiresAtPast] = new(FixInput,
            "`expiresAt` 不在未來。",
            "改用未來的時間。"),
        [ApiKeyFailureCodes.AgentSandboxOnly] = new(Never,
            "AI 代理人只能建立與變更 `Sandbox` 金鑰。",
            "改用 `Sandbox`；其他環境請使用者自己操作。"),
        [ApiKeyFailureCodes.SignatureRequiredByScope] = new(FixInput,
            "scope 需要簽章，金鑰卻是 `Bearer`。",
            "建立 `Signature` 金鑰並附 `publicKey`；既有 `Bearer` 金鑰不能輪替，須另建。"),
        [ApiKeyFailureCodes.ValidationErrorPublicKeyInvalid] = new(FixInput,
            "`Signature` 金鑰缺 `publicKey`，或它不是 P-384 SPKI PEM（未壓縮點）。",
            "附上符合格式的公鑰。"),
        [ApiKeyFailureCodes.ValidationErrorPublicKeyUnexpected] = new(FixInput,
            "`Bearer` 金鑰帶了 `publicKey`。",
            "移除 `publicKey`，或改建 `Signature` 金鑰。"),
        [ApiKeyFailureCodes.PublicKeyAlreadyRegistered] = new(FixInput,
            "同一租戶登記過這把公鑰（含已撤銷的金鑰）。",
            "產生新的金鑰對。"),

        [AccessGrantValidationFailureCodes.GrantNotFound] = new(FixInput,
            "`grantId` 不存在，或不屬於這個租戶與 Consumer。",
            "用授權清單確認 `grantId`。"),
        [AccessGrantValidationFailureCodes.GrantNotActive] = new(ReloadFirst,
            "授權不是 `Active`（待審、已拒絕或已收回）。",
            "查授權狀態；生效後再送，或改用其他授權。"),
        [AccessGrantValidationFailureCodes.ScopeNotGranted] = new(FixInput,
            "有 scope 屬於別的團隊但沒帶 `grantId`，或不在該授權內。",
            "帶涵蓋所有 scope 的 `grantId`，或移除該 scope；授權不足時先申請或修改授權。"),

        [RotateKeyFailureCodes.ValidationErrorGracePeriodInvalid] = new(FixInput,
            "`gracePeriod` 不是大於 0 的 ISO 8601 Duration，或超過平台上限。",
            "改用上限內的值（例如 `PT24H`），或省略。"),
        [RotateKeyFailureCodes.RotationInProgress] = new(ReloadFirst,
            "同一 Consumer 與環境已有輪替中的金鑰。",
            "等寬限期結束，或撤銷輪替中的舊金鑰後再送。"),
        [RotateKeyFailureCodes.KeyAlreadyExpired] = new(Never,
            "金鑰已過到期時間，不能輪替。",
            "建立新金鑰。"),

        [ResumeKeyFailureCodes.RequiresSecurityAdmin] = new(Never,
            "這把金鑰是資安層級暫停的，租戶角色不能恢復。",
            "請資安管理員恢復。"),
        [SuspendKeyFailureCodes.HumanActorRequired] = new(Never,
            "暫停只能由人員操作，系統帳號不行。",
            "交由有權限的人員處理。"),
        [LockKeyFailureCodes.KeyRotating] = new(ReloadFirst,
            "金鑰輪替中，仍可使用，但不能鎖定。",
            "通知管理員改用暫停或撤銷。"),
        [LockKeyFailureCodes.ValidationErrorRuleIdTooLong] = new(FixInput,
            "`ruleId` 超過 200 字元。",
            "縮短 `ruleId`。"),
        [LockKeyFailureCodes.ValidationErrorEvidenceTooLarge] = new(FixInput,
            "`evidence` 超過 16 KiB。",
            "只保留判斷所需的內容。"),

        [RevokeLeakedKeysFailureCodes.ValidationErrorIdentifierRequired] = new(FixInput,
            "沒給 `apiKey` 也沒給 `prefix`。",
            "至少給一個。"),
        [RevokeLeakedKeysFailureCodes.ValidationErrorApiKeyFormat] = new(FixInput,
            "`apiKey` 不是本系統的金鑰格式。",
            "送完整的金鑰，或改用 `prefix`。"),
        [RevokeLeakedKeysFailureCodes.LeakedPrefixAmbiguous] = new(FixInput,
            "這個前綴對到多個租戶的金鑰；沒有撤銷任何一把，已通知資安管理員。",
            "有完整金鑰時改送 `apiKey`，否則交人工處理。"),

        [SettingsFailureCodes.AuditRetentionShortened] = new(FixInput,
            "縮短稽核保存期限會刪除舊紀錄，但沒有確認；沒有任何變更。",
            "依回應的 `affectedAuditEntries` 經人確認後，帶 `confirmAuditDeletion: true` 重送。"),
    });
}
