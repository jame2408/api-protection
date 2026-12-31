using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.ExpireKey;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Audit.RecordAuditEntry;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>api-spec.md §3.2.5 includeRotationPair. Keys are created and rotated through the API.</summary>
[Collection(MessagingTestGroup.Name)]
public class SuspendRotationPairTests(MessagingFixture fixture)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithThePair_BothKeysAreSuspendedAndRefused(bool fromOldKey)
    {
        var pair = await RotatedPairAsync();
        var (target, other) = fromOldKey ? (pair.Old, pair.New) : (pair.New, pair.Old);

        var response = await SuspendAsync(pair.Seed, target.Id, includePair: true);

        response.GetProperty("keyId").GetGuid().Should().Be(target.Id);
        response.GetProperty("pairedKeyId").GetGuid().Should().Be(other.Id);
        (await ValidateAsync(pair.Seed, pair.Old)).Should().Be("KEY_INACTIVE");
        (await ValidateAsync(pair.Seed, pair.New)).Should().Be("KEY_INACTIVE");
        (await StoredAsync(pair.Old.Id)).SuspendedBySecurity.Should().BeTrue();
        (await StoredAsync(pair.New.Id)).SuspendedBySecurity.Should().BeTrue();

        var audit = await SuspensionAuditAsync(pair.Seed);
        audit.Select(e => e.ResourceId).Should().BeEquivalentTo(pair.Old.Id.ToString(), pair.New.Id.ToString());
        audit.Should().OnlyContain(e => e.Reason == "leaked" && e.ActorId == "platform-admin-1");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithoutTheFlag_OnlyTheNamedKeyIsSuspended(bool fromOldKey)
    {
        var pair = await RotatedPairAsync();
        var (target, other) = fromOldKey ? (pair.Old, pair.New) : (pair.New, pair.Old);

        var response = await SuspendAsync(pair.Seed, target.Id, includePair: null);

        response.GetProperty("pairedKeyId").ValueKind.Should().Be(JsonValueKind.Null);
        (await ValidateAsync(pair.Seed, target)).Should().Be("KEY_INACTIVE");
        (await ValidateAsync(pair.Seed, other)).Should().BeNull();
    }

    [Fact]
    public async Task ATenantAdminsPairSuspension_IsNotASecurityOne()
    {
        var pair = await RotatedPairAsync();

        await SuspendAsync(pair.Seed, pair.Old.Id, includePair: true, TenantAdmin(pair.Seed));

        (await StoredAsync(pair.Old.Id)).SuspendedBySecurity.Should().BeFalse();
        var successor = await StoredAsync(pair.New.Id);
        successor.Status.Should().Be(ApiKeyStatus.Suspended);
        successor.SuspendedBySecurity.Should().BeFalse();
    }

    [Fact]
    public async Task SecurityLevel_TakesOverATenantSuspendedPartner()
    {
        var pair = await RotatedPairAsync();
        await SuspendAsync(pair.Seed, pair.New.Id, includePair: null, TenantAdmin(pair.Seed));

        var response = await SuspendAsync(pair.Seed, pair.Old.Id, includePair: true);

        response.GetProperty("pairedKeyId").GetGuid().Should().Be(pair.New.Id);
        (await StoredAsync(pair.New.Id)).SuspendedBySecurity.Should().BeTrue();
    }

    [Fact]
    public async Task APartnerAlreadySuspendedBySecurity_IsSkipped()
    {
        var pair = await RotatedPairAsync();
        await SuspendAsync(pair.Seed, pair.New.Id, includePair: null);

        var response = await SuspendAsync(pair.Seed, pair.Old.Id, includePair: true, TenantAdmin(pair.Seed));

        response.GetProperty("pairedKeyId").ValueKind.Should().Be(JsonValueKind.Null);
        response.GetProperty("lifecycleStatus").GetString().Should().Be("Suspended");
        (await StoredAsync(pair.New.Id)).SuspendedBySecurity.Should().BeTrue();
        (await SuspensionCountAsync(pair.New.Id)).Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARevokedPartner_IsSkipped(bool fromOldKey)
    {
        var pair = await RotatedPairAsync();
        var (target, other) = fromOldKey ? (pair.Old, pair.New) : (pair.New, pair.Old);
        await PostAsync($"{pair.Seed.KeyUrl(other.Id)}/revoke", new { reason = "gone" });

        var response = await SuspendAsync(pair.Seed, target.Id, includePair: true);

        response.GetProperty("pairedKeyId").ValueKind.Should().Be(JsonValueKind.Null);
        (await StoredAsync(target.Id)).Status.Should().Be(ApiKeyStatus.Suspended);
        (await StoredAsync(other.Id)).Status.Should().Be(ApiKeyStatus.Revoked);
    }

    [Fact]
    public async Task AfterTheRotationHasEnded_TheSuccessorIsSuspendedAlone()
    {
        var pair = await RotatedPairAsync();
        var past = fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().AddMinutes(-1);
        // 只有舊金鑰到期這條路徑會讓新金鑰保留 predecessorKeyId。
        await WithDbAsync(db => db.ApiKeys.Where(k => k.Id == pair.Old.Id).ExecuteUpdateAsync(
            set => set.SetProperty(k => k.ExpiresAt, past)));
        using (var scope = fixture.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<IExpireKeyScanHandler>().HandleAsync();

        var response = await SuspendAsync(pair.Seed, pair.New.Id, includePair: true);

        response.GetProperty("pairedKeyId").ValueKind.Should().Be(JsonValueKind.Null);
        (await StoredAsync(pair.New.Id)).PredecessorKeyId.Should().Be(pair.Old.Id);
        (await StoredAsync(pair.Old.Id)).Status.Should().Be(ApiKeyStatus.Expired);
    }

    [Fact]
    public async Task Resume_DoesNotCascade_AndTheOldKeyReturnsToItsRotation()
    {
        var pair = await RotatedPairAsync();
        var deadline = (await StoredAsync(pair.Old.Id)).GraceDeadline;
        await SuspendAsync(pair.Seed, pair.New.Id, includePair: true);

        await PostAsync($"{pair.Seed.KeyUrl(pair.Old.Id)}/resume", null);

        var old = await StoredAsync(pair.Old.Id);
        old.Status.Should().Be(ApiKeyStatus.Rotating);
        old.GraceDeadline.Should().Be(deadline);
        (await StoredAsync(pair.New.Id)).Status.Should().Be(ApiKeyStatus.Suspended);
    }

    [Fact]
    public async Task AnotherTenant_CanNeitherReachNorBeReachedByThePair()
    {
        var pair = await RotatedPairAsync();
        var bystander = await RotatedPairAsync();
        using var client = Client(TestTokenFactory.CreatePlatformAdminToken());

        using var crossTenant = await client.PostAsJsonAsync(
            $"{bystander.Seed.KeyUrl(pair.Old.Id)}/suspend", new { reason = "leaked", includeRotationPair = true });
        crossTenant.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await StoredAsync(pair.New.Id)).Status.Should().Be(ApiKeyStatus.Active);

        await SuspendAsync(pair.Seed, pair.Old.Id, includePair: true);

        (await ValidateAsync(bystander.Seed, bystander.Old)).Should().BeNull();
        (await ValidateAsync(bystander.Seed, bystander.New)).Should().BeNull();
    }

    [Fact]
    public async Task APartnerChangedMeanwhile_RejectsTheWholeSuspension()
    {
        var pair = await RotatedPairAsync();
        using var client = Client(TestTokenFactory.CreatePlatformAdminToken());
        await using var other = new NpgsqlConnection(fixture.PostgresConnectionString);
        await other.OpenAsync();
        var transaction = await other.BeginTransactionAsync();
        await using (var update = new NpgsqlCommand(
            $"UPDATE \"ApiKeys\" SET \"Name\" = 'renamed' WHERE \"Id\" = '{pair.New.Id}'", other, transaction))
            await update.ExecuteNonQueryAsync();

        // 請求讀到舊版本後卡在列鎖上，commit 之後它的版本就過期了。
        var pending = client.PostAsJsonAsync(
            $"{pair.Seed.KeyUrl(pair.Old.Id)}/suspend", new { reason = "leaked", includeRotationPair = true });
        await using var probe = new NpgsqlConnection(fixture.PostgresConnectionString);
        await probe.OpenAsync();
        await using var waiting = new NpgsqlCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'",
            probe);
        await Eventually.UntilAsync(
            async () => (long)(await waiting.ExecuteScalarAsync())! > 0, "the suspension should be blocked");
        await transaction.CommitAsync();

        using var response = await pending;
        response.StatusCode.Should().Be(HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync());
        (await StoredAsync(pair.Old.Id)).Status.Should().Be(ApiKeyStatus.Rotating);
        (await StoredAsync(pair.New.Id)).Status.Should().Be(ApiKeyStatus.Active);
        (await SuspensionCountAsync(pair.Old.Id)).Should().Be(0);
    }

    private sealed record Seed(string TenantId, string ConsumerId, string Scope)
    {
        public string KeyUrl(Guid keyId) => $"/api/v1/tenants/{TenantId}/keys/{keyId}";
    }

    private sealed record Key(Guid Id, string Raw);

    private sealed record Pair(Seed Seed, Key Old, Key New);

    private async Task<Pair> RotatedPairAsync()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var seed = new Seed(tenantId, "c-" + tenantId, "read:" + tenantId);
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
            ctx.AddSeedTenant(tenantId);
            ctx.AddSeedConsumer(seed.ConsumerId, tenantId);
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ScopeRegistryEntries.Add(new(seed.Scope));
            await db.SaveChangesAsync();
        }

        var created = await PostAsync(
            $"/api/v1/tenants/{tenantId}/consumers/{seed.ConsumerId}/keys",
            new
            {
                name = "key",
                environment = "Production",
                scopes = new[] { seed.Scope },
                expiresAt = DateTimeOffset.UtcNow.AddDays(90),
            });
        var old = new Key(created.GetProperty("keyId").GetGuid(), created.GetProperty("rawKey").GetString()!);
        var successor = (await PostAsync($"{seed.KeyUrl(old.Id)}/rotate", new { })).GetProperty("newKey");

        return new Pair(seed, old, new Key(
            successor.GetProperty("keyId").GetGuid(), successor.GetProperty("rawKey").GetString()!));
    }

    private static string TenantAdmin(Seed seed)
        => TestTokenFactory.CreateTenantAdminToken(tenantId: seed.TenantId);

    /// <param name="includePair">Null leaves the field out of the body.</param>
    private Task<JsonElement> SuspendAsync(Seed seed, Guid keyId, bool? includePair, string? token = null)
    {
        object body = includePair is null
            ? new { reason = "leaked" }
            : new { reason = "leaked", includeRotationPair = includePair.Value };

        return PostAsync($"{seed.KeyUrl(keyId)}/suspend", body, token);
    }

    private HttpClient Client(string token)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    private async Task<JsonElement> PostAsync(string url, object? body, string? token = null)
    {
        using var client = Client(token ?? TestTokenFactory.CreatePlatformAdminToken());
        using var response = await client.PostAsync(url, body is null ? null : JsonContent.Create(body));
        var text = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue("{0} {1}: {2}", url, response.StatusCode, text);
        using var json = JsonDocument.Parse(text);

        return json.RootElement.Clone();
    }

    /// <returns>The error code, or null when the key is accepted.</returns>
    private async Task<string?> ValidateAsync(Seed seed, Key key)
    {
        var body = await PostAsync(
            "/api/internal/v1/validate-key",
            new { apiKey = key.Raw, sourceIp = "203.0.113.9", requestedScope = seed.Scope, environment = "Production" },
            TestTokenFactory.CreateKeyValidatorToken());

        return body.GetProperty("valid").GetBoolean() ? null : body.GetProperty("errorCode").GetString();
    }

    private async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<ApiKey> StoredAsync(Guid keyId)
    {
        using var scope = fixture.Factory.Services.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().ApiKeys
            .AsNoTracking().SingleAsync(k => k.Id == keyId);
    }

    private async Task<int> SuspensionCountAsync(Guid keyId)
    {
        using var scope = fixture.Factory.Services.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages
            .CountAsync(m => m.EventType == "KeySuspended" && m.AggregateId == keyId.ToString());
    }

    // 直接把 outbox 紀錄交給稽核 handler，不經 broker。
    private async Task<List<AuditEntry>> SuspensionAuditAsync(Seed seed)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var handler = scope.ServiceProvider.GetRequiredService<IRecordAuditEntryHandler>();
        var messages = await db.OutboxMessages.AsNoTracking()
            .Where(m => m.TenantId == seed.TenantId && m.EventType == "KeySuspended")
            .ToListAsync();
        foreach (var message in messages)
            (await handler.HandleAsync(OutboxRelay.ToEnvelope(message))).IsSuccess.Should().BeTrue();

        return await db.AuditEntries.AsNoTracking()
            .Where(e => e.TenantId == seed.TenantId && e.Action == "KEY_SUSPENDED")
            .ToListAsync();
    }
}
