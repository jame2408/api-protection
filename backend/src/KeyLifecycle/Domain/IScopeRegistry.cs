using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.KeyLifecycle.Domain;

public interface IScopeRegistry
{
    Task<bool> AllExistAsync(IEnumerable<string> scopes, CancellationToken cancel = default);

    Task<bool> AnyDisabledAsync(IReadOnlyList<string> scopes, CancellationToken cancel = default);

    /// <summary>Whether holding any of the scopes obliges a key to sign its requests (ADR-037 §2).</summary>
    Task<bool> AnyRequiresSignatureAsync(IReadOnlyList<string> scopes, CancellationToken cancel = default);

    /// <summary>Tracked.</summary>
    Task<ScopeRegistryEntry?> FindAsync(string name, CancellationToken cancel = default);

    /// <summary>Untracked.</summary>
    Task<IReadOnlyList<ScopeRegistryEntry>> ListByOwnerAsync(Guid teamId, CancellationToken cancel = default);

    Task<int> CountPendingAsync(IReadOnlyList<Guid> teamIds, CancellationToken cancel = default);

    /// <summary>Ids of the teams owning any of the scopes.</summary>
    Task<IReadOnlyList<Guid>> ListOwnerIdsAsync(IReadOnlyList<string> scopes, CancellationToken cancel = default);

    Task<IReadOnlyList<string>> ListNamesUnownedOrOwnedByAsync(
        IReadOnlyList<Guid> teamIds, CancellationToken cancel = default);

    /// <summary>Untracked, by name.</summary>
    Task<PageSlice<ScopeRegistryEntry>> ListAsync(
        ScopeRegistrationFilter filter, PageRequest<string> page, CancellationToken cancel = default);

    void Add(ScopeRegistryEntry entry);

    void Remove(ScopeRegistryEntry entry);

    Task<IReadOnlyList<string>> ListNamesAsync(CancellationToken cancel = default);

    Task<IReadOnlyList<string>> ListNamesRequiringSignatureAsync(CancellationToken cancel = default);
}
