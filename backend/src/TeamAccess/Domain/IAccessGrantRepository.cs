namespace ApiKeyManagement.TeamAccess.Domain;

public interface IAccessGrantRepository
{
    void Add(AccessGrant grant);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
