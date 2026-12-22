namespace ApiKeyManagement.TenantManagement.Domain;

public interface IConsumerRepository
{
    void Add(Consumer consumer);

    Task<bool> ExistsByNameAsync(string name, string tenantId, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
