namespace ApiKeyManagement.KeyLifecycle.Domain;

public interface IScopeRegistry
{
    Task<bool> AllExistAsync(IEnumerable<string> scopes, CancellationToken cancel = default);

    /// <summary>Tracked.</summary>
    Task<ScopeRegistryEntry?> FindAsync(string name, CancellationToken cancel = default);

    Task<IReadOnlyList<string>> ListNamesByOwnerAsync(Guid teamId, CancellationToken cancel = default);

    /// <summary>Untracked.</summary>
    Task<IReadOnlyList<ScopeRegistryEntry>> ListByOwnerAsync(Guid teamId, CancellationToken cancel = default);

    /// <summary>Ids of the teams owning any of the scopes.</summary>
    Task<IReadOnlyList<Guid>> ListOwnerIdsAsync(IReadOnlyList<string> scopes, CancellationToken cancel = default);

    Task<IReadOnlyList<string>> ListNamesUnownedOrOwnedByAsync(
        IReadOnlyList<Guid> teamIds, CancellationToken cancel = default);

    void Add(ScopeRegistryEntry entry);

    Task<IReadOnlyList<string>> ListNamesAsync(CancellationToken cancel = default);
}
