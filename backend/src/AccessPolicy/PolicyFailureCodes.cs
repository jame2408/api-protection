namespace ApiKeyManagement.AccessPolicy;

public static class PolicyFailureCodes
{
    // api-spec.md §3.3「金鑰或策略不存在」— 共用碼（§2.2）。
    public const string PolicyNotFound = "NOT_FOUND";
}
