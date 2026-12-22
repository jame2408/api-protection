using ApiKeyManagement.AccessPolicy.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class AccessPolicyRepository(AppDbContext db) : IAccessPolicyRepository
{
    public void Add(ApiKeyManagement.AccessPolicy.Domain.AccessPolicy policy)
        => db.AccessPolicies.Add(policy);

    public Task<bool> ExistsForKeyAsync(Guid keyId, CancellationToken cancel = default)
        => db.AccessPolicies.AnyAsync(p => p.KeyId == keyId, cancel);
}
