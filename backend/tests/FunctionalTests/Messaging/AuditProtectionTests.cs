using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Testcontainers.PostgreSql;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>What gets said when the protection of the audit log does not hold, or is being loosened.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class AuditProtectionTests(MessagingFixture fixture) : IAsyncLifetime
{
    private const string Url = "/api/v1/admin/settings";

    private RecordingNotificationSender Sender
        => (RecordingNotificationSender)fixture.Factory.Services.GetRequiredService<INotificationSender>();

    private int _alreadySent;

    private Notification[] Sent(string type)
        => Sender.Sent.Skip(_alreadySent).Where(n => n.Data.GetValueOrDefault("type") == type).ToArray();

    public async Task InitializeAsync()
    {
        await ResetSettingsAsync();
        // 其他測試清掉的紀錄先回報掉，之後只看本測試的。
        await ReviewAsync(new CapturingLoggerProvider());
        _alreadySent = Sender.Sent.Count;
    }

    public Task DisposeAsync() => ResetSettingsAsync();

    [Fact]
    public async Task ShorteningTheAuditRetention_IsAnnounced_OnceItIsSaved()
    {
        using var admin = Client("auditor-root");
        await SeedEntriesAsync(ageInDays: 500, count: 3);

        using var unconfirmed = await admin.PutAsJsonAsync(Url, Body("0", 365, confirm: false));
        unconfirmed.StatusCode.Should().Be(HttpStatusCode.Conflict);
        Sent("AUDIT_RETENTION_SHORTENED").Should().BeEmpty();
        using var saved = await admin.PutAsJsonAsync(Url, Body("0", 365, confirm: true));

        saved.StatusCode.Should().Be(HttpStatusCode.OK);
        var notice = Sent("AUDIT_RETENTION_SHORTENED").Should().ContainSingle().Subject;
        notice.TenantId.Should().Be("platform");
        notice.Data.Should().Contain("severity", "High").And.Contain("previousDays", "1095")
            .And.Contain("newDays", "365").And.Contain("changedBy", "auditor-root")
            .And.ContainKey("estimatedDeletions");
        int.Parse(notice.Data["estimatedDeletions"], System.Globalization.CultureInfo.InvariantCulture)
            .Should().BeGreaterThanOrEqualTo(3);
        notice.Message.Should().Contain("1095").And.Contain("365").And.Contain("auditor-root");
    }

    [Fact]
    public async Task KeepingAuditEntriesLonger_IsNotAnnounced()
    {
        using var admin = Client("auditor-root");

        using var saved = await admin.PutAsJsonAsync(Url, Body("0", 3650, confirm: false));

        saved.StatusCode.Should().Be(HttpStatusCode.OK);
        Sent("AUDIT_RETENTION_SHORTENED").Should().BeEmpty();
    }

    [Fact]
    public async Task ANotificationThatDoesNotGetThrough_LeavesTheSettingSaved()
    {
        using var admin = Client("auditor-root");
        using var failing = Sender.FailWhen(n => n.TenantId == "platform");

        using var saved = await admin.PutAsJsonAsync(Url, Body("0", 365, confirm: true));

        saved.StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.GetFromJsonAsync<JsonElement>(Url)).GetProperty("auditRetentionDays").GetInt32()
            .Should().Be(365);
    }

    [Fact]
    public async Task APurgeBeyondTheConfiguredRetention_IsReportedOnce()
    {
        // 設定保留 1095 天，卻有人直接呼叫函式刪掉 365 天以前的。
        await SeedEntriesAsync(ageInDays: 500, count: 2);
        await WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "SELECT purge_audit_entries(now() - interval '366 days')"));
        var log = new CapturingLoggerProvider();

        using (Sender.FailWhen(n => n.TenantId == "platform"))
            await ReviewAsync(log);
        await ReviewAsync(log);
        var afterwards = new CapturingLoggerProvider();
        await ReviewAsync(afterwards);

        var notice = Sent("AUDIT_PURGE_OUTSIDE_RETENTION").Should().ContainSingle().Subject;
        notice.TenantId.Should().Be("platform");
        notice.Data.Should().Contain("severity", "Critical");
        notice.Message.Should().Contain("1095");
        log.Entries.Should().Contain(e => e.Level == LogLevel.Error);
        afterwards.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task ThePurgeTheSystemDoesItself_IsNotReported()
    {
        await SeedEntriesAsync(ageInDays: 1100, count: 2);
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<DataRetention>().PurgeAsync();
        var log = new CapturingLoggerProvider();

        await ReviewAsync(log);

        Sent("AUDIT_PURGE_OUTSIDE_RETENTION").Should().BeEmpty();
        log.Entries.Should().BeEmpty();
    }

    // 保留期限調長之後，先前照舊設定清掉的不算。
    [Fact]
    public async Task APurgeFromBeforeTheRetentionWasLengthened_IsNotReported()
    {
        await SeedEntriesAsync(ageInDays: 500, count: 2);
        await WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "SELECT purge_audit_entries(now() - interval '367 days')"));
        await WithDbAsync(async db =>
        {
            var id = Guid.NewGuid();
            db.AuditEntries.Add(new AuditEntry
            {
                EventId = id,
                TenantId = "platform",
                ActorType = "User",
                ActorId = "root",
                ActorName = "root",
                Action = AuditActions.PlatformSettingsChanged,
                ResourceType = "PlatformSettings",
                ResourceId = "platform",
                SnapshotBefore = """{"auditRetentionDays":365}""",
                SnapshotAfter = """{"auditRetentionDays":1095}""",
                OccurredAt = DateTimeOffset.UtcNow,
                CorrelationId = id,
            });
            await db.SaveChangesAsync();
        });
        var log = new CapturingLoggerProvider();

        await ReviewAsync(log);

        Sent("AUDIT_PURGE_OUTSIDE_RETENTION").Should().BeEmpty();
    }

    [Fact]
    public async Task AnAccountThatOwnsTheAuditTable_IsWarnedAbout_AndAnotherIsNot()
    {
        var role = "restricted_" + Guid.NewGuid().ToString("N");
        // 角色名稱不能用參數帶入。
        var create = $"""CREATE ROLE {role} LOGIN PASSWORD 'restricted'; GRANT SELECT, INSERT ON "AuditEntries" TO {role};""";
        await WithDbAsync(db => db.Database.ExecuteSqlRawAsync(create));
        var restricted = new NpgsqlConnectionStringBuilder(fixture.PostgresConnectionString)
        {
            Username = role,
            Password = "restricted",
        }.ConnectionString;

        var owner = await CheckAccountAsync(fixture.PostgresConnectionString);
        var other = await CheckAccountAsync(restricted);
        var unreachable = await CheckAccountAsync("Host=127.0.0.1;Port=1;Username=x;Password=x;Timeout=1");

        owner.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("AuditEntries"));
        other.Should().BeEmpty();
        unreachable.Should().NotContain(e => e.Message.Contains("superuser"));
    }

    [Theory]
    [InlineData("Production", true)]
    [InlineData("Development", false)]
    public async Task TheAccountIsChecked_OutsideDevelopmentOnly(string environment, bool warned)
    {
        var log = new CapturingLoggerProvider();
        await using var host = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(log));
        });
        using var client = host.CreateClient();

        Func<bool> said = () => log.Entries.Any(e => e.Message.Contains("tamper protection"));
        for (var i = 0; i < 100 && !said(); i++)
            await Task.Delay(50);

        said().Should().Be(warned);
    }

    private static async Task<IReadOnlyCollection<(LogLevel Level, string Message)>> CheckAccountAsync(
        string connectionString)
    {
        var log = new CapturingLoggerProvider();
        var services = new ServiceCollection()
            .AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString))
            .AddLogging(logging => logging.AddProvider(log).AddFilter("Microsoft", LogLevel.None))
            .AddSingleton<AuditAccountCheckBackgroundService>();
        await using var provider = services.BuildServiceProvider();
        var check = provider.GetRequiredService<AuditAccountCheckBackgroundService>();

        await check.StartAsync(CancellationToken.None);
        await check.ExecuteTask!;

        return log.Entries.Where(e => e.Level >= LogLevel.Warning).ToList();
    }

    private async Task ReviewAsync(CapturingLoggerProvider log)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        using var logging = LoggerFactory.Create(builder => builder.AddProvider(log));
        var review = ActivatorUtilities.CreateInstance<AuditPurgeReview>(
            scope.ServiceProvider, logging.CreateLogger<AuditPurgeReview>());

        await review.RunAsync();
    }

    private Task SeedEntriesAsync(int ageInDays, int count)
        => WithDbAsync(async db =>
        {
            db.AuditEntries.AddRange(Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).Select(id => new AuditEntry
            {
                EventId = id,
                TenantId = "tenant-protection",
                ActorType = "System",
                ActorId = "system",
                ActorName = "system",
                Action = AuditActions.KeyCreated,
                ResourceType = "ApiKey",
                ResourceId = id.ToString(),
                OccurredAt = DateTimeOffset.UtcNow.AddDays(-ageInDays),
                CorrelationId = id,
            }));
            await db.SaveChangesAsync();
        });

    private Task ResetSettingsAsync()
        => WithDbAsync(db => db.Database.ExecuteSqlRawAsync("""DELETE FROM "PlatformSettings" """));

    private async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private HttpClient Client(string sub)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreatePlatformAdminToken(sub));

        return client;
    }

    private static JsonObject Body(string version, int auditDays, bool confirm)
        => new()
        {
            ["maxGracePeriodDays"] = 7,
            ["suspendedTenantBlocksKeys"] = true,
            ["securityEventRetentionDays"] = 185,
            ["auditRetentionDays"] = auditDays,
            ["managementRequestsPerMinute"] = 300,
            ["heavyOperationsPerMinute"] = 30,
            ["anonymousRequestsPerMinute"] = 60,
            ["maxKeyValidityDaysProduction"] = 365,
            ["maxKeyValidityDaysSandbox"] = 365,
            ["keyExpiryNoticeDays"] = 30,
            ["unusedKeyNoticeDays"] = 90,
            ["suspendUnusedKeys"] = false,
            ["version"] = version,
            ["confirmAuditDeletion"] = confirm,
        };
}

/// <summary>What the audit retention migration refuses to do, and what it points out.</summary>
public sealed class AuditRetentionMigrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    [Fact]
    public async Task ItFails_WhenRunByAnyoneButTheOwnerOfTheAuditTable()
    {
        await using var db = await BeforeAuditRetentionAsync(_ => { });
        await db.Database.ExecuteSqlRawAsync(
            """CREATE ROLE someone_else; ALTER TABLE "AuditEntries" OWNER TO someone_else""");

        var migrate = () => db.GetService<IMigrator>().MigrateAsync();

        (await migrate.Should().ThrowAsync<PostgresException>()).Which.MessageText
            .Should().Contain("someone_else").And.Contain("AuditEntries");
        (await db.Database
                .SqlQueryRaw<int>(
                    """
                    SELECT count(*)::int AS "Value" FROM information_schema.columns
                    WHERE table_name = 'PlatformSettings' AND column_name = 'AuditRetentionDays'
                    """)
                .ToListAsync())
            .Should().Equal(0);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ItPointsOut_WhenNoRuntimeAccountCanWriteTheAuditLog(bool granted, bool noticed)
    {
        var notices = new List<string>();
        await using var db = await BeforeAuditRetentionAsync(n => notices.Add(n.MessageText));
        if (granted)
        {
            await db.Database.ExecuteSqlRawAsync(
                """CREATE ROLE app_writer; GRANT INSERT ON "AuditEntries" TO app_writer""");
        }

        await db.GetService<IMigrator>().MigrateAsync();

        notices.Any(n => n.Contains("GRANT EXECUTE", StringComparison.Ordinal)).Should().Be(noticed);
    }

    private async Task<AppDbContext> BeforeAuditRetentionAsync(Action<PostgresNotice> onNotice)
    {
        var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        connection.Notice += (_, e) => onNotice(e.Notice);
        await connection.OpenAsync();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        var before = db.Database.GetMigrations()
            .TakeWhile(id => !id.EndsWith("_AddAuditRetention", StringComparison.Ordinal))
            .Last();
        await db.GetService<IMigrator>().MigrateAsync(before);

        return db;
    }
}
