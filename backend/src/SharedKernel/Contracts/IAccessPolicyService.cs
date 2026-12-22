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
}
