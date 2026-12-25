using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>ADR-032 §1: envelope metadata captured at harvest time.</summary>
[Collection(MessagingTestGroup.Name)]
public class OutboxEnvelopeTests(MessagingFixture fixture)
{
    private const string TenantId = "tenant-envelope";

    [Fact]
    public async Task HttpRequest_RecordsActorCorrelationAndContext()
    {
        var keyId = await SeedKeyAsync();
        var correlationId = Guid.NewGuid();
        using var client = CreateClient(TestTokenFactory.CreateTenantAdminToken("admin-7", TenantId, "Ada"));
        client.DefaultRequestHeaders.Add("X-Correlation-Id", correlationId.ToString());
        client.DefaultRequestHeaders.Add("X-Request-Id", "req-42");
        client.DefaultRequestHeaders.Add("User-Agent", "envelope-test/1.0");
        // 未設定可信代理，X-Forwarded-For 不得進入稽核脈絡。
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.9");

        using var response = await RevokeAsync(client, keyId);

        response.EnsureSuccessStatusCode();
        response.Headers.GetValues("X-Correlation-Id").Should().Equal(correlationId.ToString());
        var row = await OutboxRowAsync("KeyRevoked", keyId);
        row.AggregateType.Should().Be("ApiKey");
        row.TenantId.Should().Be(TenantId);
        row.CorrelationId.Should().Be(correlationId);
        row.CausationId.Should().BeNull();
        using var actor = JsonDocument.Parse(row.Actor!);
        actor.RootElement.GetProperty("type").GetString().Should().Be("User");
        actor.RootElement.GetProperty("id").GetString().Should().Be("admin-7");
        actor.RootElement.GetProperty("name").GetString().Should().Be("Ada");
        using var context = JsonDocument.Parse(row.Context!);
        context.RootElement.GetProperty("requestId").GetString().Should().Be("req-42");
        context.RootElement.GetProperty("userAgent").GetString().Should().Be("envelope-test/1.0");
        context.RootElement.GetProperty("sourceIp").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-guid")]
    public async Task HttpRequest_WithoutUsableCorrelationId_GeneratesOne(string? header)
    {
        var keyId = await SeedKeyAsync();
        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());
        if (header is not null)
            client.DefaultRequestHeaders.Add("X-Correlation-Id", header);

        using var response = await RevokeAsync(client, keyId);

        var echoed = Guid.Parse(response.Headers.GetValues("X-Correlation-Id").Single());
        echoed.Should().NotBeEmpty();
        (await OutboxRowAsync("KeyRevoked", keyId)).CorrelationId.Should().Be(echoed);
    }

    [Fact]
    public async Task OutsideHttp_RecordsSystemActor()
    {
        var keyId = await SeedKeyAsync();

        var row = await OutboxRowAsync("KeyCreated", keyId);

        using var actor = JsonDocument.Parse(row.Actor!);
        actor.RootElement.GetProperty("type").GetString().Should().Be("System");
        actor.RootElement.GetProperty("id").GetString().Should().Be("system");
        row.CorrelationId.Should().NotBeNull().And.NotBe(Guid.Empty);
        using var context = JsonDocument.Parse(row.Context!);
        context.RootElement.GetProperty("sourceIp").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task EventsOfOneAggregateInOneSave_KeepEmissionOrderInSequence()
    {
        // 重複多輪：EventId 是隨機值，單輪有一半機率碰巧排對。
        for (var round = 0; round < 10; round++)
        {
            var keyId = await SeedKeyAsync();
            using var scope = fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var key = await db.ApiKeys.SingleAsync(k => k.Id == keyId);
            key.Revoke("ordering", new Actor(ActorType.System, "test", "test"));
            key.NotifyLeakDetected();

            await db.SaveChangesAsync();

            var types = await db.OutboxMessages
                .Where(m => m.AggregateId == keyId.ToString() && m.EventType != "KeyCreated")
                .OrderBy(m => m.Sequence)
                .Select(m => m.EventType)
                .ToListAsync();
            types.Should().Equal("KeyRevoked", "KeyLeakNotificationRequested");
        }
    }

    [Fact]
    public async Task Migration_BackfillsAggregateTypeAndTenantOfExistingRows()
    {
        var connectionString = new NpgsqlConnectionStringBuilder(fixture.PostgresConnectionString)
        {
            Database = "backfill"
        }.ConnectionString;
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("AddConsumerProfile");
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "ApiKeys" ("Id", "ConsumerId", "TenantId", "Name", "Environment", "Scopes", "Status",
                                   "KeyPrefix", "KeyHash", "CreatedAt", "ExpiresAt", "PolicyId")
            VALUES ('11111111-1111-1111-1111-111111111111', 'c', 'tenant-old', 'k', 'Production', '[]', 'Active',
                    'p', 'h', now(), now(), '22222222-2222-2222-2222-222222222222');
            INSERT INTO "OutboxMessages" ("EventId", "EventType", "AggregateId", "OccurredAt", "Payload", "CreatedAt")
            VALUES
              (gen_random_uuid(), 'KeyCreated', '11111111-1111-1111-1111-111111111111', now(), '[]', now() - interval '3 s'),
              (gen_random_uuid(), 'PolicyCreated', '22222222-2222-2222-2222-222222222222', now(),
               jsonb_build_object('keyId', '11111111-1111-1111-1111-111111111111'), now() - interval '2 s'),
              (gen_random_uuid(), 'KeyRevoked', '33333333-3333-3333-3333-333333333333', now(), '[]', now() - interval '1 s');
            """);

        await migrator.MigrateAsync();

        var rows = await db.OutboxMessages.AsNoTracking().OrderBy(m => m.Sequence).ToListAsync();
        rows.Select(m => (m.EventType, m.AggregateType, m.TenantId)).Should().Equal(
            ("KeyCreated", "ApiKey", "tenant-old"),
            ("PolicyCreated", "AccessPolicy", "tenant-old"),
            ("KeyRevoked", "ApiKey", null));
        rows.Should().OnlyContain(m => m.Attempts == 0);
        // 推不出 TenantId 的舊列直接放棄。
        rows.Select(m => m.DeadLetteredAt is not null).Should().Equal(false, false, true);
    }

    private async Task<Guid> SeedKeyAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = TenantId };
        var key = ctx.AddSeedKey($"key-{Guid.NewGuid():N}", withPolicy: false);
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        return key.Id;
    }

    private HttpClient CreateClient(string token)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    private static Task<HttpResponseMessage> RevokeAsync(HttpClient client, Guid keyId) =>
        client.PostAsJsonAsync($"/api/v1/tenants/{TenantId}/keys/{keyId}/revoke", new { reason = "test" });

    private async Task<OutboxMessage> OutboxRowAsync(string eventType, Guid aggregateId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.OutboxMessages.AsNoTracking()
            .SingleAsync(m => m.EventType == eventType && m.AggregateId == aggregateId.ToString());
    }
}
