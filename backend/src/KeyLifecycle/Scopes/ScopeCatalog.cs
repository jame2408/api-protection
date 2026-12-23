using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.KeyLifecycle.Scopes;

public class ScopeCatalog(IScopeRegistry registry) : IScopeCatalog
{
    public async Task<ScopeOwnership?> FindAsync(string name, CancellationToken cancel = default)
    {
        var entry = await registry.FindAsync(name, cancel);

        return entry is null ? null : new ScopeOwnership(entry.ScopeName, entry.OwnerTeamId);
    }

    public async Task AssignOwnerAsync(string name, Guid ownerTeamId, CancellationToken cancel = default)
    {
        var entry = await registry.FindAsync(name, cancel);
        if (entry is not null)
            entry.OwnerTeamId = ownerTeamId;
    }

    public void Register(string name, Guid ownerTeamId)
        => registry.Add(new ScopeRegistryEntry(name) { OwnerTeamId = ownerTeamId });
}
