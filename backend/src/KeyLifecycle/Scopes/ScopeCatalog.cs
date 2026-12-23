using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.KeyLifecycle.Scopes;

public class ScopeCatalog(IScopeRegistry registry) : IScopeCatalog
{
    public void Register(string name, Guid ownerTeamId)
        => registry.Add(new ScopeRegistryEntry(name) { OwnerTeamId = ownerTeamId });
}
