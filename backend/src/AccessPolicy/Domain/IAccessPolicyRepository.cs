namespace ApiKeyManagement.AccessPolicy.Domain;

public interface IAccessPolicyRepository
{
    // 只加入 unit of work，不提交：建立 policy 一律併入金鑰那次提交（I2 同一交易）。
    void Add(AccessPolicy policy);

    // Tracked — caller mutates and persists via SaveChangesAsync.
    Task<AccessPolicy?> GetByKeyIdAsync(Guid keyId, string tenantId, CancellationToken cancel = default);

    // Untracked — validation hot path only reads.
    Task<AccessPolicy?> ReadByKeyIdAsync(Guid keyId, string tenantId, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);

    Task<bool> ExistsForKeyAsync(Guid keyId, CancellationToken cancel = default);
}
