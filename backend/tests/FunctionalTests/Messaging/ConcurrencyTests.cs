using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TestInfrastructure;
using ApiKeyManagement.SharedKernel.Contracts;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>
/// ADR-033 §3. The race is forced, not hoped for: a held database lock keeps every writer waiting
/// until all requests have read the same state.
/// </summary>
[Collection(MessagingTestGroup.Name)]
public class ConcurrencyTests(MessagingFixture fixture)
{
    private static string ConsumerOf(string tenantId) => "c-" + tenantId;
    private const string Scope = "conc:read";

    [Fact]
    public async Task ConcurrentCreates_AtOneBelowTheLimit_AdmitExactlyOne()
    {
        var tenantId = await SeedConsumerAsync(activeKeys: 9);

        var responses = await RaceAsync(
            "LOCK TABLE \"ApiKeys\" IN EXCLUSIVE MODE",
            Enumerable.Range(0, 5).Select(i => Create(tenantId, $"new-{i}")).ToArray());

        responses.Count(r => r.Status == HttpStatusCode.Created).Should().Be(1);
        responses.Where(r => r.Status != HttpStatusCode.Created).Should().HaveCount(4)
            .And.OnlyContain(r => r.Status == HttpStatusCode.Conflict && r.ErrorCode == "KEY_LIMIT_EXCEEDED");
        (await ActiveKeysAsync(tenantId)).Should().Be(10);
    }

    [Fact]
    public async Task ConcurrentScopeRegistrations_AtOneBelowTheLimit_AdmitExactlyOne()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        Guid teamId;
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
            ctx.AddSeedTenant(tenantId);
            teamId = ctx.AddSeedTeam("seeded", ConsumerOf(tenantId), "admin-1").Id;
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ScopeRegistryEntries.AddRange(Enumerable.Range(0, 49).Select(i =>
                new ScopeRegistryEntry($"held{i}:{tenantId}") { OwnerTeamId = teamId, Status = ScopeStatus.Pending }));
            await db.SaveChangesAsync();
        }

        var responses = await RaceAsync(
            "LOCK TABLE \"ScopeRegistry\" IN EXCLUSIVE MODE",
            Enumerable.Range(0, 4).Select(i => (Func<HttpClient, Task<HttpResponseMessage>>)(client =>
                client.PostAsJsonAsync(
                    $"/api/v1/tenants/{tenantId}/teams/{teamId}/scopes", new { name = $"new{i}:{tenantId}" }))).ToArray(),
            TestTokenFactory.CreateConsumerToken(
                sub: "admin-1", tenantId: tenantId, consumerId: ConsumerOf(tenantId)));

        responses.Count(r => r.Status == HttpStatusCode.Created).Should().Be(1);
        responses.Where(r => r.Status != HttpStatusCode.Created).Should().HaveCount(3)
            .And.OnlyContain(r => r.Status == HttpStatusCode.Conflict && r.ErrorCode == "SCOPE_PENDING_LIMIT_EXCEEDED");
    }

    [Fact]
    public async Task ConcurrentCreates_WithOneName_AdmitExactlyOne()
    {
        var tenantId = await SeedConsumerAsync(activeKeys: 0);

        var responses = await RaceAsync(
            "LOCK TABLE \"ApiKeys\" IN EXCLUSIVE MODE",
            Enumerable.Range(0, 3).Select(_ => Create(tenantId, "same-name")).ToArray());

        responses.Count(r => r.Status == HttpStatusCode.Created).Should().Be(1);
        responses.Where(r => r.Status != HttpStatusCode.Created)
            .Should().OnlyContain(r => r.Status == HttpStatusCode.Conflict);
        (await ActiveKeysAsync(tenantId)).Should().Be(1);
    }

    [Fact]
    public async Task ConcurrentRevokeAndResume_NeverUndoTheRevocation()
    {
        var tenantId = await SeedConsumerAsync(activeKeys: 0);
        var keyId = await SeedKeyAsync(tenantId, ApiKeyStatus.Suspended);
        var keys = $"/api/v1/tenants/{tenantId}/keys/{keyId}";

        var responses = await RaceAsync(
            $"SELECT 1 FROM \"ApiKeys\" WHERE \"Id\" = '{keyId}' FOR UPDATE",
            [
                client => client.PostAsJsonAsync($"{keys}/revoke", new { reason = "race" }),
                client => client.PostAsync($"{keys}/resume", null)
            ]);

        responses.Select(r => r.Status).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        responses.Single(r => r.Status == HttpStatusCode.Conflict).ErrorCode.Should().Be("CONFLICT");

        var revokeWon = responses[0].Status == HttpStatusCode.OK;
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == keyId);
        stored.Status.Should().Be(revokeWon ? ApiKeyStatus.Revoked : ApiKeyStatus.Active);
    }

    [Fact]
    public async Task ConcurrentRotations_InOneScope_LeaveOnlyOneRotating()
    {
        var tenantId = await SeedConsumerAsync(activeKeys: 0);
        var first = await SeedKeyAsync(tenantId, ApiKeyStatus.Active, "first");
        var second = await SeedKeyAsync(tenantId, ApiKeyStatus.Active, "second");

        var responses = await RaceAsync(
            "LOCK TABLE \"ApiKeys\" IN EXCLUSIVE MODE",
            new[] { first, second }.Select(keyId => (Func<HttpClient, Task<HttpResponseMessage>>)(client =>
                client.PostAsJsonAsync($"/api/v1/tenants/{tenantId}/keys/{keyId}/rotate", new { }))).ToArray());

        responses.Count(r => r.Status == HttpStatusCode.OK).Should().Be(1);
        responses.Single(r => r.Status != HttpStatusCode.OK)
            .Should().Be((HttpStatusCode.Conflict, "ROTATION_IN_PROGRESS"));
    }

    [Fact]
    public async Task ConcurrentGrantRevocationAndKeyCreation_LeaveNoLiveKeyUnderTheGrant()
    {
        var (tenantId, grantId) = await SeedGrantAsync(AccessGrantStatus.Active);
        await SeedKeyUnderGrantAsync(tenantId, grantId);

        var responses = await RaceAsync(
            "LOCK TABLE \"ApiKeys\" IN EXCLUSIVE MODE",
            [
                client => client.PostAsJsonAsync(
                    $"/api/v1/tenants/{tenantId}/consumers/{ConsumerOf(tenantId)}/keys",
                    new
                    {
                        name = "raced",
                        environment = "Production",
                        scopes = new[] { GrantScope(tenantId) },
                        expiresAt = DateTimeOffset.UtcNow.AddDays(30),
                        grantId
                    }),
                client => client.PostAsJsonAsync(
                    $"/api/v1/tenants/{tenantId}/access-grants/{grantId}/revoke", new { reason = "race" })
            ]);

        responses[1].Status.Should().Be(HttpStatusCode.OK);
        if (responses[0].Status != HttpStatusCode.Created)
            responses[0].Should().Be((HttpStatusCode.Conflict, "GRANT_NOT_ACTIVE"));
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.ApiKeys.AsNoTracking().Where(k => k.GrantId == grantId).Select(k => k.Status).ToListAsync())
            .Should().NotBeEmpty().And.OnlyContain(status => status == ApiKeyStatus.Revoked);
    }

    [Fact]
    public async Task GrantRevocation_LosingToALockOnTheSameKey_RetriesAndStillRevokesIt()
    {
        var (tenantId, grantId) = await SeedGrantAsync(AccessGrantStatus.Active);
        var keyId = await SeedKeyUnderGrantAsync(tenantId, grantId);

        // 依序排隊：鎖定先拿到金鑰列，收回讀到的版本在它 commit 後就過期了。
        var responses = await RaceAsync(
            $"SELECT 1 FROM \"ApiKeys\" WHERE \"Id\" = '{keyId}' FOR UPDATE",
            [
                client => SendAsync(
                    client, TestTokenFactory.CreateKeyLockerToken(), $"/internal/keys/{keyId}/lock",
                    new
                    {
                        tenantId,
                        ruleId = "rule-1",
                        severity = "High",
                        reason = "anomaly",
                        detectedAt = DateTimeOffset.UtcNow,
                        evidence = new { }
                    }),
                client => client.PostAsJsonAsync(
                    $"/api/v1/tenants/{tenantId}/access-grants/{grantId}/revoke", new { reason = "race" })
            ],
            inOrder: true);

        responses.Select(r => r.Status).Should().Equal(HttpStatusCode.OK, HttpStatusCode.OK);
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == keyId)).Status.Should().Be(ApiKeyStatus.Revoked);
        var events = await db.OutboxMessages.AsNoTracking()
            .Where(m => (m.AggregateId == keyId.ToString() || m.AggregateId == grantId.ToString())
                        && m.EventType != "KeyCreated")
            .Select(m => m.EventType)
            .ToListAsync();
        events.Should().BeEquivalentTo("KeyLocked", "KeyRevoked", "AccessGrantRevoked");
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string token, string url, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client.SendAsync(request);
    }

    [Fact]
    public async Task ConcurrentApprovals_AdmitExactlyOne()
    {
        var (tenantId, grantId) = await SeedGrantAsync(AccessGrantStatus.Requested);
        var url = $"/api/v1/tenants/{tenantId}/access-grants/{grantId}/approve";

        var responses = await RaceAsync(
            $"SELECT 1 FROM \"AccessGrants\" WHERE \"Id\" = '{grantId}' FOR UPDATE",
            [client => client.PostAsync(url, null), client => client.PostAsync(url, null)],
            ProviderAdmin(tenantId));

        responses.Count(r => r.Status == HttpStatusCode.OK).Should().Be(1);
        responses.Single(r => r.Status != HttpStatusCode.OK).Should().Be((HttpStatusCode.Conflict, "CONFLICT"));
    }

    [Fact]
    public async Task ConcurrentAccessRequests_ForOnePair_LeaveOnlyOne()
    {
        var (tenantId, grantId) = await SeedGrantAsync(AccessGrantStatus.Rejected);
        Guid providerId, consumerId;
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var seeded = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AccessGrants
                .AsNoTracking().SingleAsync(g => g.Id == grantId);
            (providerId, consumerId) = (seeded.ProviderTeamId, seeded.ConsumerTeamId);
        }

        Func<HttpClient, Task<HttpResponseMessage>> request = client => client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/teams/{consumerId}/access-requests",
            new { providerTeamId = providerId, scopes = new[] { GrantScope(tenantId) }, justification = "race" });
        var responses = await RaceAsync(
            "LOCK TABLE \"AccessGrants\" IN EXCLUSIVE MODE",
            [request, request],
            TestTokenFactory.CreateConsumerToken(
                sub: "consumer-admin", tenantId: tenantId, consumerId: ConsumerOf(tenantId)));

        responses.Count(r => r.Status == HttpStatusCode.Created).Should().Be(1);
        responses.Single(r => r.Status != HttpStatusCode.Created).Status.Should().Be(HttpStatusCode.Conflict);
    }

    private static string GrantScope(string tenantId) => "race:" + tenantId;

    private static string ProviderAdmin(string tenantId)
        => TestTokenFactory.CreateConsumerToken(
            sub: "provider-admin", tenantId: tenantId, consumerId: "p-" + tenantId);

    private async Task<(string TenantId, Guid GrantId)> SeedGrantAsync(AccessGrantStatus status)
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        ctx.AddSeedTenant(tenantId);
        var provider = ctx.AddSeedTeam("provider", "p-" + tenantId, "provider-admin");
        var consumer = ctx.AddSeedTeam("consumer", ConsumerOf(tenantId), "consumer-admin");
        db.ScopeRegistryEntries.Add(new ScopeRegistryEntry(GrantScope(tenantId)) { OwnerTeamId = provider.Id });
        var grant = ctx.AddSeedGrant(provider, consumer, GrantScope(tenantId), status);
        await db.SaveChangesAsync();

        return (tenantId, grant.Id);
    }

    private async Task<Guid> SeedKeyUnderGrantAsync(string tenantId, Guid grantId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        var key = ctx.AddSeedKey("existing", consumerId: ConsumerOf(tenantId));
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Entry(key).Property(k => k.GrantId).CurrentValue = grantId;
        await db.SaveChangesAsync();

        return key.Id;
    }

    private static Func<HttpClient, Task<HttpResponseMessage>> Create(string tenantId, string name)
        => client => client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/consumers/{ConsumerOf(tenantId)}/keys",
            new
            {
                name,
                environment = "Production",
                scopes = new[] { Scope },
                expiresAt = DateTimeOffset.UtcNow.AddDays(30)
            });

    /// <summary>Holds <paramref name="blockingSql"/>'s lock until every request is waiting on the database.</summary>
    private async Task<(HttpStatusCode Status, string? ErrorCode)[]> RaceAsync(
        string blockingSql, Func<HttpClient, Task<HttpResponseMessage>>[] requests, string? token = null,
        bool inOrder = false)
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", token ?? TestTokenFactory.CreatePlatformAdminToken());

        await using var blocker = new NpgsqlConnection(fixture.PostgresConnectionString);
        await blocker.OpenAsync();
        var transaction = await blocker.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand(blockingSql, blocker, transaction))
            await command.ExecuteNonQueryAsync();

        var pending = new List<Task<HttpResponseMessage>>();
        foreach (var send in requests)
        {
            pending.Add(send(client));
            // 列鎖依排隊順序放行。
            if (inOrder)
                await WaitForLockWaitersAsync(pending.Count);
        }

        await WaitForLockWaitersAsync(requests.Length);
        await transaction.RollbackAsync();

        var results = new List<(HttpStatusCode, string?)>();
        foreach (var response in await Task.WhenAll(pending))
        {
            using (response)
            {
                var body = await response.Content.ReadAsStringAsync();
                results.Add((response.StatusCode, ErrorCodeOf(body)));
            }
        }

        return [.. results];
    }

    private async Task WaitForLockWaitersAsync(int expected)
    {
        await using var connection = new NpgsqlConnection(fixture.PostgresConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'",
            connection);

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while ((long)(await command.ExecuteScalarAsync())! < expected)
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "every request should be blocked by now");
            await Task.Delay(20);
        }
    }

    private static string? ErrorCodeOf(string body)
    {
        if (body.Length == 0)
            return null;

        using var document = JsonDocument.Parse(body);
        return document.RootElement.TryGetProperty("errorCode", out var code) ? code.GetString() : null;
    }

    private async Task<string> SeedConsumerAsync(int activeKeys)
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        ctx.AddSeedTenant(tenantId);
        ctx.AddSeedConsumer(ConsumerOf(tenantId), tenantId);
        if (!await db.ScopeRegistryEntries.AnyAsync(s => s.ScopeName == Scope))
            db.ScopeRegistryEntries.Add(new ScopeRegistryEntry(Scope));
        for (var i = 0; i < activeKeys; i++)
            ctx.AddSeedKey($"seed-{i}", consumerId: ConsumerOf(tenantId));
        await db.SaveChangesAsync();

        return tenantId;
    }

    private async Task<Guid> SeedKeyAsync(string tenantId, ApiKeyStatus status, string name = "contested")
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        var key = ctx.AddSeedKey(name, consumerId: ConsumerOf(tenantId), status: status);
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        return key.Id;
    }

    private async Task<int> ActiveKeysAsync(string tenantId)
    {
        using var scope = fixture.Factory.Services.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().ApiKeys
            .CountAsync(k => k.TenantId == tenantId && k.Status == ApiKeyStatus.Active);
    }
}
