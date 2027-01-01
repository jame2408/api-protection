using ApiKeyManagement.SharedWeb;
using static ApiKeyManagement.SharedWeb.RetryAdvice;

namespace ApiKeyManagement.Monitoring;

internal static class MonitoringErrorGuide
{
    public static readonly ErrorGuide Instance = new(new Dictionary<string, ErrorExplanation>
    {
        [MonitoringFailureCodes.RuleNameDuplicate] = new(FixInput,
            "已有同名偵測規則。",
            "換一個名稱，或更新既有規則。"),
        [MonitoringFailureCodes.ValidationErrorActionInvalid] = new(FixInput,
            "`action` 不是 `Lock` 或 `Notify`。",
            "改用這兩個值之一。"),
        [MonitoringFailureCodes.ValidationErrorConditionInvalid] = new(FixInput,
            "`condition` 缺欄位或值不合：`window` 須大於 0 且不超過 24 小時；`static` 門檻須有不小於 0 的 `value`；"
            + "`baseline` 只搭 `REQUEST_RATE`，須有大於 0 的 `multiplier` 與 `baseline`。",
            "依欄位說明修正。"),
        [MonitoringFailureCodes.ValidationErrorCooldownNotPositive] = new(FixInput,
            "`cooldown` 不是大於 0、不超過 30 天的 ISO 8601 Duration。",
            "改用例如 `PT1H`。"),
        [MonitoringFailureCodes.ValidationErrorNoUpdateFields] = new(FixInput,
            "沒有任何要更新的欄位。",
            "至少帶 `condition`、`action`、`cooldown` 之一。"),
        [MonitoringFailureCodes.ValidationErrorIsActiveRequired] = new(FixInput,
            "缺 `isActive`。",
            "帶 `true` 或 `false`。"),
        [MonitoringFailureCodes.ValidationErrorResolutionRequired] = new(FixInput,
            "`resolution` 空白或缺漏。",
            "填處理結果。"),
        [MonitoringFailureCodes.ValidationErrorResolutionTooLong] = new(FixInput,
            "`resolution` 超過 1000 字元。",
            "縮短內容。"),
    });
}
