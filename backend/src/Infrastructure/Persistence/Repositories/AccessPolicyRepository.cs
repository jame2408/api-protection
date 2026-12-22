using ApiKeyManagement.AccessPolicy.Domain;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class AccessPolicyRepository(AppDbContext db) : IAccessPolicyRepository
{
    public void Add(ApiKeyManagement.AccessPolicy.Domain.AccessPolicy policy)
        => db.AccessPolicies.Add(policy);
}
