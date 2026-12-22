namespace ApiKeyManagement.TenantManagement.Domain;

public interface ITenantRepository
{
    void Add(Tenant tenant);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
