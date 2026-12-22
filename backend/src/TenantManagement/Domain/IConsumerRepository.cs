namespace ApiKeyManagement.TenantManagement.Domain;

public interface IConsumerRepository
{
    void Add(Consumer consumer);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
