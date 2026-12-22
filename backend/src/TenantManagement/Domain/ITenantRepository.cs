namespace ApiKeyManagement.TenantManagement.Domain;

public interface ITenantRepository
{
    void Add(Tenant tenant);

    Task<bool> ExistsByNameAsync(string name, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
