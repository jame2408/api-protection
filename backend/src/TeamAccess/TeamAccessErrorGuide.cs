using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using static ApiKeyManagement.SharedWeb.RetryAdvice;

namespace ApiKeyManagement.TeamAccess;

internal static class TeamAccessErrorGuide
{
    public static readonly ErrorGuide Instance = new(new Dictionary<string, ErrorExplanation>
    {
        [AccessGrantFailureCodes.AlreadyExists] = new(ReloadFirst,
            "這兩個團隊之間已有待審或生效中的授權。",
            "查既有授權；要改 scope 就修改它，不要另行申請。"),
        [AccessGrantFailureCodes.ScopeNotOwnedByProvider] = new(ReloadFirst,
            "有 scope 目前不屬於提供方團隊。",
            "查提供方團隊的 scope 後修正清單；核准時遇到則拒絕該申請或變更。"),
        [AccessGrantFailureCodes.ValidationErrorScopesUnchanged] = new(FixInput,
            "送的 `scopes` 與目前授權相同。",
            "沒有要變更就不必送。"),
        [AccessGrantFailureCodes.ValidationErrorJustificationEmpty] = new(FixInput,
            "`justification` 空白或缺漏。",
            "填申請理由。"),
        [AccessGrantFailureCodes.ValidationErrorJustificationTooLong] = new(FixInput,
            "`justification` 超過 1000 字元。",
            "縮短理由。"),
        [AccessGrantFailureCodes.ValidationErrorSelfRequest] = new(FixInput,
            "提供方與申請方是同一個團隊。",
            "改指定別的 `providerTeamId`；自己團隊的 scope 不需授權。"),
        [TeamFailureCodes.ValidationErrorAdminsEmpty] = new(FixInput,
            "`adminSubjects` 沒有任何項目。",
            "至少指定一位管理者。"),
        [TeamFailureCodes.ValidationErrorAdminsTooMany] = new(FixInput,
            "`adminSubjects` 超過 50 個。",
            "減少到 50 個以內。"),
        [TeamFailureCodes.ValidationErrorAdminInvalid] = new(FixInput,
            "`adminSubjects` 有空白或超過 200 字元的項目。",
            "每項填使用者權杖的 `sub`。"),
        [TeamFailureCodes.NameDuplicate] = new(FixInput,
            "這個租戶已有同名團隊。",
            "換一個名稱。"),
        [TeamFailureCodes.ConsumerAlreadyLinked] = new(ReloadFirst,
            "這個 Consumer 已連到另一個團隊。",
            "查團隊清單；沿用該團隊，或改用別的 Consumer。"),
        [TeamFailureCodes.ValidationErrorScopeNameInvalid] = new(FixInput,
            "scope 名稱格式不符。",
            "用 `資源:動作`，僅小寫英數與 `.`、`_`、`-`，最多 200 字元。"),
        [TeamFailureCodes.ScopeNameDuplicate] = new(FixInput,
            "這個 scope 名稱已被登記。",
            "換一個名稱。"),
        [TeamFailureCodes.ScopePendingLimitExceeded] = new(ReloadFirst,
            "這個租戶待審的 scope 已達 50 個。",
            "等平台審核後再登記。"),
        [TeamFailureCodes.ScopeInActiveGrant] = new(ReloadFirst,
            "目前擁有團隊仍有包含此 scope 的生效授權。",
            "先修改或收回那些授權。"),
        [TeamFailureCodes.ScopeInUse] = new(ReloadFirst,
            "變更會影響持有此 scope 的既有金鑰；沒有任何變更。",
            "看回應的 `affectedKeys`、`affectedTenants`，經人確認後帶 `force: true` 重送。"),
    });
}
