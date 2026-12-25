using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Application;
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

    public Task<bool> AnyDisabledAsync(IReadOnlyList<string> scopes, CancellationToken cancel = default)
    {
        var names = scopes.ToList();

        return db.ScopeRegistryEntries.AnyAsync(
            s => names.Contains(s.ScopeName) && s.Status == ScopeStatus.Disabled, cancel);
    }

    public Task<bool> AnyRequiresSignatureAsync(
        IReadOnlyList<string> scopes, CancellationToken cancel = default)
    {
        var names = scopes.ToList();

        return db.ScopeRegistryEntries.AnyAsync(s => names.Contains(s.ScopeName) && s.RequiresSignature, cancel);
    }

    public Task<ScopeRegistryEntry?> FindAsync(string name, CancellationToken cancel = default)
        => db.ScopeRegistryEntries.FirstOrDefaultAsync(s => s.ScopeName == name, cancel);

    public async Task<IReadOnlyList<ScopeRegistryEntry>> ListByOwnerAsync(
        Guid teamId, CancellationToken cancel = default)
        => await db.ScopeRegistryEntries.AsNoTracking()
            .Where(s => s.OwnerTeamId == teamId)
            .ToListAsync(cancel);

    public Task<int> CountPendingAsync(IReadOnlyList<Guid> teamIds, CancellationToken cancel = default)
    {
        var ids = teamIds.ToList();

        return db.ScopeRegistryEntries.CountAsync(
            s => s.Status == ScopeStatus.Pending && s.OwnerTeamId != null && ids.Contains(s.OwnerTeamId.Value),
            cancel);
    }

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

    public async Task<PageSlice<ScopeRegistryEntry>> ListAsync(
        ScopeRegistrationFilter filter, PageRequest<string> page, CancellationToken cancel = default)
    {
        var matching = db.ScopeRegistryEntries.AsNoTracking();
        if (filter.Status is { } status)
            matching = matching.Where(s => s.Status == status);
        if (filter.Owned is { } owned)
            matching = matching.Where(s => (s.OwnerTeamId != null) == owned);
        if (!string.IsNullOrEmpty(filter.Name))
        {
            var pattern = LikePattern.Contains(filter.Name);
            matching = matching.Where(s => EF.Functions.ILike(s.ScopeName, pattern, LikePattern.EscapeCharacter));
        }

        var total = await matching.CountAsync(cancel);
        if (page.After is { } after)
        {
            var name = after.Id;
            matching = matching.Where(s => EF.Functions.GreaterThan(
                ValueTuple.Create(s.ScopeName), ValueTuple.Create(name)));
        }

        var items = await matching.OrderBy(s => s.ScopeName).Take(page.Take).ToListAsync(cancel);

        return new PageSlice<ScopeRegistryEntry>(items, total);
    }

    public void Add(ScopeRegistryEntry entry) => db.ScopeRegistryEntries.Add(entry);

    public void Remove(ScopeRegistryEntry entry) => db.ScopeRegistryEntries.Remove(entry);

    public async Task<IReadOnlyList<string>> ListNamesRequiringSignatureAsync(CancellationToken cancel = default)
        => await db.ScopeRegistryEntries.AsNoTracking()
            .Where(s => s.RequiresSignature)
            .Select(s => s.ScopeName)
            .ToListAsync(cancel);

    public async Task<IReadOnlyList<string>> ListNamesAsync(CancellationToken cancel = default)
        => await db.ScopeRegistryEntries.AsNoTracking()
            .Where(s => s.Status == ScopeStatus.Approved)
            .Select(s => s.ScopeName)
            .ToListAsync(cancel);
}
