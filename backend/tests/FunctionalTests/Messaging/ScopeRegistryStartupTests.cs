using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>The platform's own scopes are filled from configuration at startup.</summary>
[Collection(MessagingTestGroup.Name)]
public class ScopeRegistryStartupTests(MessagingFixture fixture)
{
    [Fact]
    public async Task ConfiguredScopes_AreAddedTrimmed_AndNothingIsRemoved()
    {
        await ResetAsync("legacy:read");

        using (var first = StartHost(" orders:read ", "orders:write", "orders:read"))
            (await ScopesAsync(first)).Should().BeEquivalentTo("legacy:read", "orders:read", "orders:write");
        using var restarted = StartHost("orders:read");

        (await ScopesAsync(restarted)).Should().BeEquivalentTo("legacy:read", "orders:read", "orders:write");
    }

    [Fact]
    public async Task AScopeAnotherInstanceIsStillInserting_DoesNotFailStartup()
    {
        await ResetAsync();
        await using var other = new NpgsqlConnection(fixture.PostgresConnectionString);
        await other.OpenAsync();
        await using var transaction = await other.BeginTransactionAsync();
        await using var insert = new NpgsqlCommand(
            """INSERT INTO "ScopeRegistry" ("ScopeName") VALUES ('orders:read')""", other, transaction);
        await insert.ExecuteNonQueryAsync();

        var starting = Task.Run(async () =>
        {
            using var host = StartHost("orders:read", "orders:write");
            return await ScopesAsync(host);
        });
        await WaitUntilBlockedAsync(starting);
        await transaction.CommitAsync();

        (await starting).Should().BeEquivalentTo("orders:read", "orders:write");
    }

    [Fact]
    public async Task NoConfiguredScopesAndAnEmptyRegistry_WarnsOnce()
    {
        await ResetAsync();
        var log = new CapturingLoggerProvider();

        using var host = StartHost([], log);
        _ = host.Services;

        log.Entries.Where(e => e.Message.Contains("ScopeRegistry:Scopes")).Should().ContainSingle()
            .Which.Level.Should().Be(LogLevel.Warning);
    }

    [Fact]
    public async Task NoConfiguredScopesButAFilledRegistry_DoesNotWarn()
    {
        await ResetAsync("orders:read");
        var log = new CapturingLoggerProvider();

        using var host = StartHost([], log);
        _ = host.Services;

        log.Entries.Should().NotContain(e => e.Message.Contains("ScopeRegistry:Scopes"));
    }

    [Fact]
    public async Task AConfiguredNameATeamHoldsOrAwaitsReview_IsReportedAndLeftAsItIs()
    {
        await ResetAsync("orders:read");
        var owner = Guid.NewGuid();
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ScopeRegistryEntries.AddRange(
                new ScopeRegistryEntry("owned:read") { OwnerTeamId = owner },
                new ScopeRegistryEntry("waiting:read") { OwnerTeamId = owner, Status = ScopeStatus.Pending });
            await db.SaveChangesAsync();
        }
        var log = new CapturingLoggerProvider();

        using var host = StartHost(["orders:read", "owned:read", "waiting:read"], log);
        _ = host.Services;

        log.Entries.Where(e => e.Level == LogLevel.Error).Should().ContainSingle()
            .Which.Message.Should().Contain("owned:read").And.Contain("waiting:read").And.NotContain("orders:read");
        using var check = host.Services.CreateScope();
        (await check.ServiceProvider.GetRequiredService<AppDbContext>().ScopeRegistryEntries.AsNoTracking()
                .Where(s => s.OwnerTeamId == owner).OrderBy(s => s.ScopeName).Select(s => s.Status).ToListAsync())
            .Should().Equal(ScopeStatus.Approved, ScopeStatus.Pending);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public async Task NewlyConfiguredScopes_RequireSignaturesUnlessTurnedOff(string setting, bool required)
    {
        await ResetAsync("legacy:read");

        // 測試 factory 預設關閉，產品預設值另外固定。
        new ScopeRegistryOptions().RequireSignatureByDefault.Should().BeTrue();
        await using var host = StartHost("orders:read").WithWebHostBuilder(
            builder => builder.UseSetting("ScopeRegistry:RequireSignatureByDefault", setting));
        using var scope = host.Services.CreateScope();
        var entries = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .ScopeRegistryEntries.AsNoTracking().ToDictionaryAsync(s => s.ScopeName, s => s.RequiresSignature);

        entries["orders:read"].Should().Be(required);
        // 既有列不因設定改變。
        entries["legacy:read"].Should().BeFalse();
    }

    private WebApplicationFactory<Program> StartHost(params string[] scopes) => StartHost(scopes, log: null);

    // Production：所有環境都適用，且測試 factory 只在 Development 清空設定。
    private WebApplicationFactory<Program> StartHost(string[] scopes, ILoggerProvider? log) =>
        fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            for (var i = 0; i < scopes.Length; i++)
                builder.UseSetting($"ScopeRegistry:Scopes:{i}", scopes[i]);
            if (log is not null)
                builder.ConfigureLogging(logging => logging.AddProvider(log));
        });

    private async Task WaitUntilBlockedAsync(Task starting)
    {
        await using var observer = new NpgsqlConnection(fixture.PostgresConnectionString);
        await observer.OpenAsync();
        await using var blocked = new NpgsqlCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE wait_event_type = 'Lock'", observer);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        while (!starting.IsCompleted && (long)(await blocked.ExecuteScalarAsync(timeout.Token))! == 0)
            await Task.Delay(20, timeout.Token);

        starting.IsCompleted.Should().BeFalse("startup should be waiting for the other instance's insert");
    }

    private async Task ResetAsync(params string[] existing)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.ScopeRegistryEntries.ExecuteDeleteAsync();
        db.ScopeRegistryEntries.AddRange(existing.Select(name => new ScopeRegistryEntry(name)));
        await db.SaveChangesAsync();
    }

    private static async Task<List<string>> ScopesAsync(WebApplicationFactory<Program> host)
    {
        using var scope = host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .ScopeRegistryEntries.Select(entry => entry.ScopeName).ToListAsync();
    }
}
