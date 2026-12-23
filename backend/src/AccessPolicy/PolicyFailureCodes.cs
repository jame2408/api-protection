namespace ApiKeyManagement.AccessPolicy;

public static class PolicyFailureCodes
{
    // api-spec.md §3.3「金鑰或策略不存在」— 共用碼（§2.2）。
    public const string PolicyNotFound = "NOT_FOUND";

    // Consumer 限自身金鑰（api-spec.md §3.3 Authorization 列）。
    public const string Forbidden = "FORBIDDEN";

    public const string KeyInTerminalState = "KEY_IN_TERMINAL_STATE";

    public const string WildcardCidrForbidden = "WILDCARD_CIDR_FORBIDDEN";

    public const string ValidationErrorQuotaPeriod = "VALIDATION_ERROR:quota_period_invalid";

    public const string BurstLimitInvalid = "BURST_LIMIT_INVALID";

    public const string ValidationErrorRateLimit = "VALIDATION_ERROR:rate_limit_not_positive";

    public const string ValidationErrorQuotaLimit = "VALIDATION_ERROR:quota_limit_not_positive";

    public const string ValidationErrorIpAllowlistRequired = "VALIDATION_ERROR:ip_allowlist_required";
    public const string ValidationErrorIpAllowlistTooMany = "VALIDATION_ERROR:ip_allowlist_too_many";
    public const string ValidationErrorCidrInvalid = "VALIDATION_ERROR:cidr_invalid";
}
