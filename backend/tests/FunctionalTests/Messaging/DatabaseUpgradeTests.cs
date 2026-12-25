using System.Text.Json;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Testcontainers.PostgreSql;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Migrations must hold on a database that already has rows, not only on an empty one.</summary>
public sealed class DatabaseUpgradeTests : IAsyncLifetime
{
    private const string LastMigrationBeforeUpgrade = "20260726084615_AddKeyHashUniqueIndex";
    private const string LastMigrationWithLastUsedAtColumn = "20261222234404_AddRotationCorrelationId";
    private static readonly DateTimeOffset LastUsedAt = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    [Fact]
    public async Task UpgradingAPopulatedDatabase_BackfillsExistingRows()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_postgres.GetConnectionString()).Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(LastMigrationBeforeUpgrade);
        var keyId = Guid.NewGuid();
        var policyId = Guid.NewGuid();
        await SeedOldRowsAsync(db, keyId, policyId);
        var olderDuplicateId = Guid.NewGuid();
        await SeedOlderDuplicateNameAsync(db, olderDuplicateId);
        // 最後使用時間的舊欄位在中途的版本才出現，要停在搬移之前寫入。
        await migrator.MigrateAsync(LastMigrationWithLastUsedAtColumn);
        await db.Database.ExecuteSqlAsync($"""UPDATE "ApiKeys" SET "LastUsedAt" = {LastUsedAt} WHERE "Id" = {keyId}""");

        await migrator.MigrateAsync();

        var tenant = await db.Tenants.AsNoTracking().SingleAsync();
        tenant.Name.Should().Be("tenant-old");
        tenant.CreatedAt.Year.Should().BeGreaterThan(2000);
        (await db.Consumers.AsNoTracking().SingleAsync()).Name.Should().Be("consumer-old");
        // 舊列不知道用的是哪個 pepper，查詢剩餘舊金鑰時要算進去。
        (await db.ApiKeys.AsNoTracking().ToListAsync()).Should().OnlyContain(k => k.PepperVersion == null);
        var usage = await db.ApiKeyUsage.AsNoTracking().SingleAsync();
        usage.Should().BeEquivalentTo(new { KeyId = keyId, LastUsedAt });

        var names = await db.ApiKeys.AsNoTracking().ToDictionaryAsync(k => k.Id, k => k.Name);
        names[keyId].Should().Be("old-key", "the newest of the duplicates keeps its name");
        names[olderDuplicateId].Should().Be($"old-key-{olderDuplicateId.ToString()[..8]}");

        var policy = await db.AccessPolicies.AsNoTracking().SingleAsync();
        policy.KeyId.Should().Be(keyId, "the old random KeyId is repaired from the key's PolicyId");
        policy.IpAllowlist.Should().BeEmpty();
        policy.RateLimitConfig.RateLimit.Should().Be(100);
        policy.RateLimitConfig.QuotaPeriod.Should().Be("PT1H");

        var messages = await db.OutboxMessages.AsNoTracking().OrderBy(m => m.Sequence).ToListAsync();
        messages.Select(m => m.EventType).Should().Equal("KeyCreated", "PolicyCreated");
        messages.Should().OnlyContain(m => m.TenantId == "tenant-old");
        messages.Select(m => m.AggregateType).Should().Equal("ApiKey", "AccessPolicy");

        // 回填後的 identity 必須接續既有序號，否則下一筆事件會撞主鍵。
        var next = new OutboxMessage
        {
            EventId = Guid.NewGuid(),
            EventType = "KeyRevoked",
            AggregateId = keyId.ToString(),
            OccurredAt = DateTimeOffset.UtcNow,
            Payload = "{}",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.OutboxMessages.Add(next);
        await db.SaveChangesAsync();
        next.Sequence.Should().BeGreaterThan(messages[^1].Sequence);
    }

    [Fact]
    public async Task UpgradingAPopulatedDatabase_RepairsOutboxActorsAndOpenRotations()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_postgres.GetConnectionString()).Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(LastMigrationBeforeUpgrade);
        var keyId = Guid.NewGuid();
        await SeedOldRowsAsync(db, keyId, Guid.NewGuid());
        await db.Database.ExecuteSqlAsync($"""UPDATE "ApiKeys" SET "Status" = 'Rotating' WHERE "Id" = {keyId}""");
        string[] actorFields = ["revokedBy", "suspendedBy", "resumedBy", "unlockedBy"];
        foreach (var field in actorFields)
        {
            var payload = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                [field] = new { type = "User", id = field, name = "operator" }
            });
            await SeedOldMessageAsync(db, "Key-" + field, keyId.ToString(), payload);
        }

        await SeedOldMessageAsync(db, "KeyOrphaned", Guid.NewGuid().ToString(), "{}");
        var before = DateTimeOffset.UtcNow;

        await migrator.MigrateAsync();

        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        foreach (var field in actorFields)
        {
            var message = messages.Single(m => m.EventType == "Key-" + field);
            OutboxRelay.ToEnvelope(message).Actor.Should().Be(new EventActor(ActorType.User, field, "operator"));
            message.DeadLetteredAt.Should().BeNull("its tenant is known, so it is still publishable");
        }

        var orphan = messages.Single(m => m.EventType == "KeyOrphaned");
        orphan.DeadLetteredAt.Should().NotBeNull();
        orphan.LastError.Should().StartWith(OutboxRelay.AbandonedPrefix).And.Contain("TenantId");
        var key = await db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == keyId);
        key.GraceDeadline.Should().BeCloseTo(before.AddHours(24), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task UpgradingAPopulatedDatabase_LeavesExistingScopesAndKeysWithoutTeams()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_postgres.GetConnectionString()).Options);
        var migrator = db.GetService<IMigrator>();
        var beforeTeams = db.Database.GetMigrations()
            .TakeWhile(id => !id.EndsWith("_AddTeams", StringComparison.Ordinal))
            .Last();
        await migrator.MigrateAsync(beforeTeams);
        var keyId = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""INSERT INTO "ScopeRegistry" ("ScopeName") VALUES ('seed:read')""");
        await db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "ApiKeys" ("Id", "ConsumerId", "TenantId", "Name", "Environment", "Scopes", "Status",
                 "KeyPrefix", "KeyHash", "CreatedAt", "ExpiresAt", "PolicyId")
             VALUES ({keyId}, 'consumer-old', 'tenant-old', 'old-key', 'Production', '["seed:read"]'::jsonb,
                 'Active', 'apk_tena_prod', 'hash-old', now(), now() + interval '30 days', {Guid.NewGuid()});
             """);

        await migrator.MigrateAsync();

        (await db.ScopeRegistryEntries.AsNoTracking().SingleAsync()).OwnerTeamId.Should().BeNull();
        var key = await db.ApiKeys.AsNoTracking().SingleAsync();
        key.GrantId.Should().BeNull();
        key.Status.Should().Be(ApiKeyManagement.KeyLifecycle.Domain.ApiKeyStatus.Active);
    }

    [Fact]
    public async Task UpgradingAPopulatedDatabase_TreatsExistingSuspensionsAsSecurityLevel()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_postgres.GetConnectionString()).Options);
        var migrator = db.GetService<IMigrator>();
        var beforeSuspensionLevel = db.Database.GetMigrations()
            .TakeWhile(id => !id.EndsWith("_AddKeySuspensionLevel", StringComparison.Ordinal))
            .Last();
        await migrator.MigrateAsync(beforeSuspensionLevel);
        var suspendedId = Guid.NewGuid();
        foreach (var (id, keyStatus) in new[] { (suspendedId, "Suspended"), (Guid.NewGuid(), "Active") })
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO "ApiKeys" ("Id", "ConsumerId", "TenantId", "Name", "Environment", "Scopes", "Status",
                     "CredentialType", "KeyPrefix", "KeyHash", "CreatedAt", "ExpiresAt", "PolicyId")
                 VALUES ({id}, 'consumer-old', 'tenant-old', {keyStatus}, 'Production', '["seed:read"]'::jsonb,
                     {keyStatus}, 'Bearer', 'apk_tena_prod', {"hash-" + keyStatus}, now(),
                     now() + interval '30 days', {Guid.NewGuid()});
                 """);
        }

        await migrator.MigrateAsync();

        var securityLevel = await db.Database
            .SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM "ApiKeys" WHERE "SuspendedBySecurity" """)
            .ToListAsync();
        securityLevel.Should().Equal(suspendedId);
    }

    [Fact]
    public async Task UpgradingAPopulatedDatabase_GivesSavedSettingsTheDefaultRateLimits()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_postgres.GetConnectionString()).Options);
        var migrator = db.GetService<IMigrator>();
        var beforeRateLimits = db.Database.GetMigrations()
            .TakeWhile(id => !id.EndsWith("_AddManagementRateLimits", StringComparison.Ordinal))
            .Last();
        await migrator.MigrateAsync(beforeRateLimits);
        await db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "PlatformSettings" ("Id", "MaxGracePeriodDays", "SuspendedTenantBlocksKeys",
                 "SecurityEventRetentionDays")
             VALUES ('platform', 14, true, 30);
             """);

        await migrator.MigrateAsync();

        var saved = await db.Database
            .SqlQuery<string>(
                $"""
                 SELECT concat_ws(',', "MaxGracePeriodDays", "ManagementRequestsPerMinute",
                     "HeavyOperationsPerMinute", "AnonymousRequestsPerMinute", "MaxKeyValidityDaysProduction",
                     "MaxKeyValidityDaysSandbox", "KeyExpiryNoticeDays", "UnusedKeyNoticeDays",
                     "SuspendUnusedKeys") AS "Value"
                 FROM "PlatformSettings"
                 """)
            .SingleAsync();
        saved.Should().Be("14,300,30,60,365,365,30,90,f");
    }

    [Fact]
    public async Task UpgradingAPopulatedDatabase_AddsTheSignedOutTokenAlertToSavedSettings()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_postgres.GetConnectionString()).Options);
        var migrator = db.GetService<IMigrator>();
        var before = db.Database.GetMigrations()
            .TakeWhile(id => !id.EndsWith("_AddLeakResponseAndKeyPolicies", StringComparison.Ordinal))
            .Last();
        await migrator.MigrateAsync(before);
        var rules = """[{"type":"KEY_GUESSING","enabled":false,"threshold":9,"windowMinutes":5}]""";
        await db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "SecurityAlertSettings" ("Id", "CooldownMinutes", "Rules")
             VALUES ('platform', 30, {rules}::jsonb);
             """);

        await migrator.MigrateAsync();

        // 看存下來的內容：讀取端本來就會補齊缺少的類型，看不出 migration 做了什麼。
        var stored = await db.Database
            .SqlQuery<string>(
                $"""
                 SELECT concat_ws(',', rule ->> 'type', rule ->> 'enabled', rule ->> 'threshold',
                     rule ->> 'windowMinutes') AS "Value"
                 FROM "SecurityAlertSettings", jsonb_array_elements("Rules") AS rule
                 """)
            .ToListAsync();
        stored.Should().Equal("KEY_GUESSING,false,9,5", "REVOKED_TOKEN_USED,true,3,60");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{"securityEventRetentionDays":90,"maxGracePeriodDays":3}""")]
    public async Task UpgradingAPopulatedDatabase_LengthensASecurityEventRetentionNobodyEverChanged(
        string? settingsBefore)
        => (await UpgradedRetentionAsync(90, settingsBefore)).Should().Be("185,1095");

    [Theory]
    [InlineData(30, null)]
    [InlineData(90, """{"securityEventRetentionDays":30,"maxGracePeriodDays":7}""")]
    public async Task UpgradingAPopulatedDatabase_KeepsASecurityEventRetentionSomeoneChose(
        int days, string? settingsBefore)
        => (await UpgradedRetentionAsync(days, settingsBefore)).Should().Be($"{days},1095");

    /// <param name="settingsBefore">What one audited settings change replaced, if there was one.</param>
    private async Task<string> UpgradedRetentionAsync(int securityEventRetentionDays, string? settingsBefore)
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_postgres.GetConnectionString()).Options);
        var migrator = db.GetService<IMigrator>();
        var before = db.Database.GetMigrations()
            .TakeWhile(id => !id.EndsWith("_AddAuditRetention", StringComparison.Ordinal))
            .Last();
        await migrator.MigrateAsync(before);
        await db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "PlatformSettings" ("Id", "MaxGracePeriodDays", "SuspendedTenantBlocksKeys",
                 "SecurityEventRetentionDays", "ManagementRequestsPerMinute", "HeavyOperationsPerMinute",
                 "AnonymousRequestsPerMinute")
             VALUES ('platform', 7, true, {securityEventRetentionDays}, 300, 30, 60);
             """);
        if (settingsBefore is not null)
        {
            var settingsAfter = $$"""{"securityEventRetentionDays":{{securityEventRetentionDays}},"maxGracePeriodDays":7}""";
            await db.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO "AuditEntries" ("EventId", "TenantId", "ActorType", "ActorId", "ActorName", "Action",
                     "ResourceType", "ResourceId", "SnapshotBefore", "SnapshotAfter", "OccurredAt", "CorrelationId")
                 VALUES ({Guid.NewGuid()}, 'platform', 'User', 'u', 'u', 'PLATFORM_SETTINGS_CHANGED',
                     'PlatformSettings', 'platform', {settingsBefore}::jsonb, {settingsAfter}::jsonb, now(),
                     {Guid.NewGuid()});
                 """);
        }

        await migrator.MigrateAsync();

        return await db.Database
            .SqlQuery<string>(
                $"""
                 SELECT concat_ws(',', "SecurityEventRetentionDays", "AuditRetentionDays") AS "Value"
                 FROM "PlatformSettings"
                 """)
            .SingleAsync();
    }

    private static Task<int> SeedOldMessageAsync(AppDbContext db, string eventType, string aggregateId, string payload)
        => db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "OutboxMessages" ("EventId", "EventType", "AggregateId", "OccurredAt", "Payload", "CreatedAt")
             VALUES ({Guid.NewGuid()}, {eventType}, {aggregateId}, now(), {payload}::jsonb, now());
             """);

    // 舊版沒有擋住並行建立，資料庫裡可能已有同名的 Active 金鑰。
    private static Task<int> SeedOlderDuplicateNameAsync(AppDbContext db, Guid keyId)
        => db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "ApiKeys" ("Id", "ConsumerId", "TenantId", "Name", "Environment", "Scopes", "Status",
                 "KeyPrefix", "KeyHash", "CreatedAt", "ExpiresAt", "PolicyId")
             VALUES ({keyId}, 'consumer-old', 'tenant-old', 'old-key', 'Production', '["seed:read"]'::jsonb,
                 'Active', 'apk_tena_prod', 'hash-older', now() - interval '1 day', now() + interval '30 days',
                 {Guid.NewGuid()});
             """);

    private static async Task SeedOldRowsAsync(AppDbContext db, Guid keyId, Guid policyId)
    {
        var keyText = keyId.ToString();
        var payload = $$"""{"keyId":"{{keyText}}"}""";
        await db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO "Tenants" ("Id", "Status") VALUES ('tenant-old', 'Active');
             INSERT INTO "Consumers" ("Id", "TenantId") VALUES ('consumer-old', 'tenant-old');
             INSERT INTO "ApiKeys" ("Id", "ConsumerId", "TenantId", "Name", "Environment", "Scopes", "Status",
                 "KeyPrefix", "KeyHash", "CreatedAt", "ExpiresAt", "PolicyId")
             VALUES ({keyId}, 'consumer-old', 'tenant-old', 'old-key', 'Production', '["seed:read"]'::jsonb,
                 'Active', 'apk_tena_prod', 'hash-old', now(), now() + interval '30 days', {policyId});
             INSERT INTO "AccessPolicies" ("Id", "KeyId", "TenantId", "CreatedAt")
             VALUES ({policyId}, {Guid.NewGuid()}, 'tenant-old', now());
             INSERT INTO "OutboxMessages" ("EventId", "EventType", "AggregateId", "OccurredAt", "Payload", "CreatedAt")
             VALUES ({Guid.NewGuid()}, 'PolicyCreated', {policyId.ToString()}, now(), {payload}::jsonb, now()),
                    ({Guid.NewGuid()}, 'KeyCreated', {keyText}, now(), '[]'::jsonb, now() - interval '1 minute');
             """);
    }
}
