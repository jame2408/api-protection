using ApiKeyManagement.SharedKernel.Application;

namespace ApiKeyManagement.TeamAccess.Domain;

/// <param name="VisibleToTeamIds">Null is unrestricted; otherwise only grants with one of these on either side.</param>
public sealed record AccessGrantFilter(
    string TenantId, Guid? ProviderTeamId, Guid? ConsumerTeamId, AccessGrantStatus? Status,
    IReadOnlyList<Guid>? VisibleToTeamIds);

public interface IAccessGrantRepository
{
    void Add(AccessGrant grant);

    /// <summary>
    /// Runs <paramref name="action"/> in a transaction holding the grant's lock (ADR-035 §4). A write
    /// collision reruns it on freshly read state, three attempts in all, so it must be repeatable.
    /// </summary>
    Task<T> InGrantScopeAsync<T>(Guid grantId, Func<Task<T>> action, CancellationToken cancel = default);

    /// <summary>Untracked, read from the database as it is now.</summary>
    Task<AccessGrant?> FindAsync(Guid grantId, string tenantId, CancellationToken cancel = default);

    /// <summary>Untracked, newest first.</summary>
    Task<PageSlice<AccessGrant>> ListAsync(
        AccessGrantFilter filter, PageRequest<Guid> page, CancellationToken cancel = default);

    /// <summary>Tracked; null when the tenant has no such grant.</summary>
    Task<AccessGrant?> GetByIdAsync(Guid grantId, string tenantId, CancellationToken cancel = default);

    /// <summary>Whether the pair already has a Requested or Active grant (INV-6).</summary>
    Task<bool> ExistsOpenAsync(Guid providerTeamId, Guid consumerTeamId, CancellationToken cancel = default);

    /// <summary>Whether an Active grant of the provider includes the scope (INV-9).</summary>
    Task<bool> ExistsActiveWithScopeAsync(Guid providerTeamId, string scope, CancellationToken cancel = default);

    /// <summary>
    /// Runs <paramref name="action"/> in a transaction holding the scope-ownership lock (INV-9).
    /// A change of ownership takes it exclusively; grant approvals share it, so they exclude the
    /// change but not each other.
    /// </summary>
    Task<T> InScopeOwnershipAsync<T>(bool changing, Func<Task<T>> action, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
