using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class ScopeRegistryRepository(AppDbContext db) : IScopeRegistry
{
    public async Task<bool> AllExistAsync(
        IEnumerable<string> scopes, CancellationToken cancel = default)
    {
        var scopeList = scopes.ToList();
        if (scopeList.Count == 0) return false;

        var existingCount = await db.ScopeRegistryEntries
            .CountAsync(s => scopeList.Contains(s.ScopeName) && s.Status == ScopeStatus.Approved, cancel);

        return existingCount == scopeList.Count;
    }

    public Task<ScopeRegistryEntry?> FindAsync(string name, CancellationToken cancel = default)
        => db.ScopeRegistryEntries.FirstOrDefaultAsync(s => s.ScopeName == name, cancel);

    public async Task<IReadOnlyList<string>> ListNamesByOwnerAsync(Guid teamId, CancellationToken cancel = default)
        => await db.ScopeRegistryEntries.AsNoTracking()
            .Where(s => s.OwnerTeamId == teamId)
            .Select(s => s.ScopeName)
            .ToListAsync(cancel);

    public async Task<IReadOnlyList<ScopeRegistryEntry>> ListByOwnerAsync(
        Guid teamId, CancellationToken cancel = default)
        => await db.ScopeRegistryEntries.AsNoTracking()
            .Where(s => s.OwnerTeamId == teamId)
            .ToListAsync(cancel);

    public async Task<IReadOnlyList<Guid>> ListOwnerIdsAsync(
        IReadOnlyList<string> scopes, CancellationToken cancel = default)
    {
        var names = scopes.ToList();

        return await db.ScopeRegistryEntries.AsNoTracking()
            .Where(s => names.Contains(s.ScopeName) && s.OwnerTeamId != null)
            .Select(s => s.OwnerTeamId!.Value)
            .Distinct()
            .ToListAsync(cancel);
    }

    public async Task<IReadOnlyList<string>> ListNamesUnownedOrOwnedByAsync(
        IReadOnlyList<Guid> teamIds, CancellationToken cancel = default)
    {
        var ids = teamIds.ToList();

        return await db.ScopeRegistryEntries.AsNoTracking()
            .Where(s => s.Status == ScopeStatus.Approved
                        && (s.OwnerTeamId == null || ids.Contains(s.OwnerTeamId.Value)))
            .Select(s => s.ScopeName)
            .ToListAsync(cancel);
    }

    public void Add(ScopeRegistryEntry entry) => db.ScopeRegistryEntries.Add(entry);

    public async Task<IReadOnlyList<string>> ListNamesAsync(CancellationToken cancel = default)
        => await db.ScopeRegistryEntries.AsNoTracking()
            .Where(s => s.Status == ScopeStatus.Approved)
            .Select(s => s.ScopeName)
            .ToListAsync(cancel);
}
