namespace ApiKeyManagement.KeyLifecycle.Domain;

public interface IScopeRegistry
{
    Task<bool> AllExistAsync(IEnumerable<string> scopes, CancellationToken cancel = default);

    /// <summary>Tracked.</summary>
    Task<ScopeRegistryEntry?> FindAsync(string name, CancellationToken cancel = default);

    Task<IReadOnlyList<string>> ListNamesByOwnerAsync(Guid teamId, CancellationToken cancel = default);

    void Add(ScopeRegistryEntry entry);

    Task<IReadOnlyList<string>> ListNamesAsync(CancellationToken cancel = default);
}
