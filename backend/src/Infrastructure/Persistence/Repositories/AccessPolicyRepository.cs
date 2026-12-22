using ApiKeyManagement.AccessPolicy.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class AccessPolicyRepository(AppDbContext db) : IAccessPolicyRepository
{
    public void Add(ApiKeyManagement.AccessPolicy.Domain.AccessPolicy policy)
        => db.AccessPolicies.Add(policy);

    public Task<ApiKeyManagement.AccessPolicy.Domain.AccessPolicy?> GetByKeyIdAsync(
        Guid keyId, string tenantId, CancellationToken cancel = default)
        => db.AccessPolicies.FirstOrDefaultAsync(p => p.KeyId == keyId && p.TenantId == tenantId, cancel);

    public Task<ApiKeyManagement.AccessPolicy.Domain.AccessPolicy?> ReadByKeyIdAsync(
        Guid keyId, string tenantId, CancellationToken cancel = default)
        => db.AccessPolicies.AsNoTracking()
            .FirstOrDefaultAsync(p => p.KeyId == keyId && p.TenantId == tenantId, cancel);

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);

    public Task<bool> ExistsForKeyAsync(Guid keyId, CancellationToken cancel = default)
        => db.AccessPolicies.AnyAsync(p => p.KeyId == keyId, cancel);
}
