using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using static ApiKeyManagement.SharedWeb.RetryAdvice;

namespace ApiKeyManagement.AccessPolicy;

internal static class AccessPolicyErrorGuide
{
    public static readonly ErrorGuide Instance = new(new Dictionary<string, ErrorExplanation>
    {
        [AccessPolicyFailureCodes.SourcePolicyNotFound] = new(Never,
            "原金鑰沒有存取政策，屬於資料異常。",
            "附 `traceId` 回報平台。"),
        [PolicyFailureCodes.WildcardCidrForbidden] = new(FixInput,
            "白名單含 `0.0.0.0/0` 或 `::/0`。",
            "不限制來源時送空陣列，否則列出實際網段。"),
        [PolicyFailureCodes.ValidationErrorCidrInvalid] = new(FixInput,
            "白名單項目不是有效的 IP 或 CIDR（IPv4 至少 /8、IPv6 至少 /16，主機位元須為 0）。",
            "修正該項目。"),
        [PolicyFailureCodes.ValidationErrorIpAllowlistRequired] = new(FixInput,
            "缺少 `ipAllowlist`。",
            "送陣列；空陣列表示不限制。"),
        [PolicyFailureCodes.ValidationErrorIpAllowlistTooMany] = new(FixInput,
            "`ipAllowlist` 超過 500 項。",
            "合併網段或刪減。"),
        [PolicyFailureCodes.ValidationErrorQuotaLimit] = new(FixInput,
            "`quotaLimit` 不是正數。",
            "改用大於 0 的整數。"),
        [PolicyFailureCodes.ValidationErrorRateLimit] = new(FixInput,
            "`rateLimit` 不是正數。",
            "改用大於 0 的整數。"),
        [PolicyFailureCodes.BurstLimitInvalid] = new(FixInput,
            "`burstLimit` 小於 `rateLimit`。",
            "讓 `burstLimit` 大於或等於 `rateLimit`。"),
        [PolicyFailureCodes.ValidationErrorQuotaPeriod] = new(FixInput,
            "`quotaPeriod` 不是支援的值。",
            "改用 `PT1M`、`PT1H`、`P1D` 或 `P1M`。"),
    });
}
