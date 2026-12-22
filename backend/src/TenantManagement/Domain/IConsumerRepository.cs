namespace ApiKeyManagement.TenantManagement.Domain;

public interface IConsumerRepository
{
    void Add(Consumer consumer);

    Task<Consumer?> GetAsync(string consumerId, string tenantId, CancellationToken cancel = default);

    Task<bool> ExistsByNameAsync(
        string name, string tenantId, string? excludeConsumerId = null, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
