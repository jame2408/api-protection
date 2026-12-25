using ApiKeyManagement.SharedKernel.Application;

namespace ApiKeyManagement.TeamAccess.Domain;

public interface ITeamRepository
{
    void Add(Team team);

    /// <summary>Every team of the tenant, untracked.</summary>
    Task<IReadOnlyList<Team>> ListAllAsync(string tenantId, CancellationToken cancel = default);

    /// <summary>Untracked, newest first.</summary>
    Task<PageSlice<Team>> ListAsync(string tenantId, PageRequest<Guid> page, CancellationToken cancel = default);

    /// <summary>Across tenants, for platform operations only. Tracked.</summary>
    Task<Team?> FindAsync(Guid teamId, CancellationToken cancel = default);

    /// <summary>Tracked; null when the tenant has no such team.</summary>
    Task<Team?> GetByIdAsync(Guid teamId, string tenantId, CancellationToken cancel = default);

    /// <summary>Across tenants, for platform queries only. Untracked.</summary>
    Task<IReadOnlyList<Team>> ListByIdsAsync(IReadOnlyList<Guid> teamIds, CancellationToken cancel = default);

    Task<bool> ExistsNameAsync(string tenantId, string name, CancellationToken cancel = default);

    Task<Team?> GetByConsumerAsync(string tenantId, string consumerId, CancellationToken cancel = default);

    /// <summary>Runs the action in a transaction, one at a time for the tenant's scope registrations.</summary>
    Task<T> InScopeRegistrationAsync<T>(
        string tenantId, Func<Task<T>> action, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
