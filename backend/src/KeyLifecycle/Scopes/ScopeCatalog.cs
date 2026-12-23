using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.KeyLifecycle.Scopes;

public class ScopeCatalog(IScopeRegistry registry, IApiKeyRepository keys) : IScopeCatalog
{
    public async Task<ScopeOwnership?> FindAsync(string name, CancellationToken cancel = default)
    {
        var entry = await registry.FindAsync(name, cancel);

        return entry is null ? null : new ScopeOwnership(entry.ScopeName, entry.OwnerTeamId, entry.Status, entry.RequiresSignature);
    }

    public async Task ApproveAsync(string name, bool requiresSignature, CancellationToken cancel = default)
    {
        var entry = await registry.FindAsync(name, cancel);
        if (entry is not null)
        {
            entry.Status = ScopeStatus.Approved;
            entry.RequiresSignature = requiresSignature;
        }
    }

    public async Task RemoveAsync(string name, CancellationToken cancel = default)
    {
        var entry = await registry.FindAsync(name, cancel);
        if (entry is not null)
            registry.Remove(entry);
    }

    public async Task SetOwnerAsync(string name, Guid? ownerTeamId, CancellationToken cancel = default)
    {
        var entry = await registry.FindAsync(name, cancel);
        if (entry is not null)
            entry.OwnerTeamId = ownerTeamId;
    }

    public async Task<IReadOnlyList<string>> ListOwnedByAsync(Guid teamId, CancellationToken cancel = default)
    {
        var registered = await ListRegisteredByAsync(teamId, cancel);

        return registered.Where(s => s.Status == ScopeStatus.Approved).Select(s => s.Name).ToList();
    }

    public async Task<IReadOnlyList<TeamScope>> ListRegisteredByAsync(
        Guid teamId, CancellationToken cancel = default)
        => (await registry.ListByOwnerAsync(teamId, cancel))
            .OrderBy(s => s.ScopeName, StringComparer.Ordinal)
            .Select(s => new TeamScope(s.ScopeName, s.Status, s.RequiresSignature))
            .ToList();

    public async Task<PageSlice<ScopeRegistration>> ListAsync(
        ScopeRegistrationFilter filter, PageRequest<string> page, CancellationToken cancel = default)
    {
        var slice = await registry.ListAsync(filter, page, cancel);
        var items = slice.Items
            .Select(e => new ScopeRegistration(
                e.ScopeName, e.Status, e.OwnerTeamId, e.CreatedAt, e.RequiresSignature))
            .ToList();

        return new PageSlice<ScopeRegistration>(items, slice.TotalCount);
    }

    public async Task<ScopeKeyImpact> CountKeysOfOthersAsync(
        string name, string tenantId, string consumerId, CancellationToken cancel = default)
    {
        var tenants = await keys.ListTenantsOfOtherHoldersAsync(name, tenantId, consumerId, cancel);

        return new ScopeKeyImpact(tenants.Count, tenants.Distinct(StringComparer.Ordinal).Count());
    }

    public async Task<ScopeKeyImpact> CountBearerKeysAsync(string name, CancellationToken cancel = default)
    {
        var tenants = await keys.ListTenantsOfBearerHoldersAsync(name, cancel);

        return new ScopeKeyImpact(tenants.Count, tenants.Distinct(StringComparer.Ordinal).Count());
    }

    public async Task SetSignatureRequirementAsync(
        string name, bool required, string auditTenantId, DateTimeOffset now, CancellationToken cancel = default)
    {
        var entry = await registry.FindAsync(name, cancel);
        entry?.ChangeSignatureRequirement(required, auditTenantId, now);
    }

    public void Register(string name, Guid ownerTeamId, DateTimeOffset now)
        => registry.Add(new ScopeRegistryEntry(name)
        {
            OwnerTeamId = ownerTeamId,
            Status = ScopeStatus.Pending,
            RequiresSignature = true,
            CreatedAt = now,
        });
}
