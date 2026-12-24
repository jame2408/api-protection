namespace ApiKeyManagement.SharedKernel.Contracts;

public record CreatePolicyResult(Guid? PolicyId, string? ErrorCode = null)
{
    public static CreatePolicyResult Created(Guid policyId) => new(policyId);

    public static CreatePolicyResult Rejected(string errorCode) => new(null, errorCode);
}

public interface IAccessPolicyService
{
    // 只加入呼叫端的 unit of work，不提交（I2：與金鑰同一交易）。
    Task<CreatePolicyResult> CreateDefaultPolicyAsync(Guid keyId, string tenantId, CancellationToken cancel = default);

    /// <summary>
    /// For the successor of a rotated key: same allowlist and rate limit. Rejected when the source has no
    /// policy, rather than falling back to the unrestricted default.
    /// </summary>
    Task<CreatePolicyResult> CopyPolicyAsync(
        Guid sourceKeyId, Guid keyId, string tenantId, CancellationToken cancel = default);
}
