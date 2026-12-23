using ApiKeyManagement.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>There is no scope admin endpoint, so a developer host seeds sample scopes on request.</summary>
[Collection(MessagingTestGroup.Name)]
public class DevelopmentScopeSeedTests(MessagingFixture fixture)
{
    [Fact]
    public async Task DevelopmentHost_WithSeedingEnabled_RegistersSampleScopesOnce()
    {
        await ClearAsync();

        using (var first = StartHost("Development"))
            (await ScopesAsync(first)).Should().Contain(["orders:read", "orders:write"]);
        using var second = StartHost("Development");

        (await ScopesAsync(second)).Should().OnlyHaveUniqueItems().And.Contain("orders:read");
    }

    [Fact]
    public async Task ProductionHost_WithSeedingEnabled_RegistersNothing()
    {
        await ClearAsync();

        using var host = StartHost("Production");

        (await ScopesAsync(host)).Should().BeEmpty();
    }

    private WebApplicationFactory<Program> StartHost(string environment) =>
        fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("DevSeed:Enabled", "true");
        });

    private async Task ClearAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().ScopeRegistryEntries.ExecuteDeleteAsync();
    }

    private static async Task<List<string>> ScopesAsync(WebApplicationFactory<Program> host)
    {
        using var scope = host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .ScopeRegistryEntries.Select(entry => entry.ScopeName).ToListAsync();
    }
}
