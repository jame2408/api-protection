using ApiKeyManagement.KeyLifecycle.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence;

/// <summary>
/// The Scope Registry has no admin endpoint yet, and without rows no key can be created. This fills
/// it with samples for local development only; how production registers scopes is still undecided.
/// </summary>
public static class DevelopmentScopeSeeder
{
    private static readonly string[] SampleScopes = ["orders:read", "orders:write", "payments:read"];

    public static async Task SeedDevelopmentScopesAsync(this AppDbContext db, CancellationToken cancel = default)
    {
        var existing = await db.ScopeRegistryEntries.Select(entry => entry.ScopeName).ToListAsync(cancel);
        db.ScopeRegistryEntries.AddRange(SampleScopes.Except(existing).Select(name => new ScopeRegistryEntry(name)));
        await db.SaveChangesAsync(cancel);
    }
}
