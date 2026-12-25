using System.Text.Json;
using ApiKeyManagement.Infrastructure.Persistence;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>
/// The one way audit entries may be removed, seen by the runtime account of a deployment that keeps
/// it apart from the table owner (docs/operations.md「資料庫帳號」).
/// </summary>
public sealed class AuditPurgeTests(AuditPurgeTests.Server server) : IClassFixture<AuditPurgeTests.Server>, IAsyncLifetime
{
    private const string Purge = "SELECT purge_audit_entries(now() - interval '400 days')";

    private readonly string _database = $"audit_{Guid.NewGuid():N}";

    public Task InitializeAsync() => server.CreateDatabaseAsync(_database);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task RemovesOnlyEntriesOlderThanTheCutoff_AndRecordsThatItDid()
    {
        await SeedAsync(ageInDays: 500, count: 3);
        await SeedAsync(ageInDays: 399, count: 2);

        (await ScalarAsync<long>(App, Purge)).Should().Be(3);

        (await ScalarAsync<long>(App, CountOf("KEY_CREATED"))).Should().Be(2);
        var record = await ScalarAsync<string>(
            App,
            """
            SELECT concat_ws('|', "TenantId", "ActorType", "ActorId", "ResourceType", "SnapshotAfter"::text)
            FROM "AuditEntries" WHERE "Action" = 'AUDIT_PURGED'
            """);
        record.Should().StartWith("platform|System|system|AuditEntry|");
        using var snapshot = JsonDocument.Parse(record[record.IndexOf('{')..]);
        snapshot.RootElement.GetProperty("count").GetInt64().Should().Be(3);
        snapshot.RootElement.GetProperty("cutoff").GetDateTimeOffset()
            .Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(-400), TimeSpan.FromHours(1));
    }

    [Fact]
    public async Task DeletesInBatches_AndRecordsOneRoundOnce()
    {
        await SeedAsync(ageInDays: 500, count: 12_000);
        var cutoff = DateTimeOffset.UtcNow.AddDays(-400);
        var batches = new List<long>();
        long deleted;
        do
        {
            deleted = await ScalarAsync<long>(App, "SELECT purge_audit_entries(@cutoff)", ("cutoff", cutoff));
            batches.Add(deleted);
        }
        while (deleted > 0);

        batches.Should().Equal(5000, 5000, 2000, 0);
        (await ScalarAsync<long>(App, CountOf("AUDIT_PURGED"))).Should().Be(1);
        (await ScalarAsync<string>(
                App, """SELECT "SnapshotAfter" ->> 'count' FROM "AuditEntries" WHERE "Action" = 'AUDIT_PURGED'"""))
            .Should().Be("12000");
    }

    [Theory]
    [InlineData("now() - interval '364 days'")]
    [InlineData("now()")]
    [InlineData("now() + interval '10 years'")]
    [InlineData("'infinity'")]
    [InlineData("NULL")]
    public async Task RefusesACutoffThatWouldReachEntriesYoungerThanAYear(string cutoff)
    {
        await SeedAsync(ageInDays: 500, count: 1);
        await SeedAsync(ageInDays: 10, count: 1);

        var call = () => ScalarAsync<long>(App, $"SELECT purge_audit_entries({cutoff})");

        (await call.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("22023");
        (await ScalarAsync<long>(App, CountOf("KEY_CREATED"))).Should().Be(2);
    }

    [Theory]
    [InlineData("""UPDATE "AuditEntries" SET "Reason" = 'x'""")]
    [InlineData("""DELETE FROM "AuditEntries" """)]
    [InlineData("""TRUNCATE "AuditEntries" """)]
    [InlineData("""ALTER TABLE "AuditEntries" DISABLE TRIGGER ALL""")]
    [InlineData("DROP FUNCTION purge_audit_entries(timestamptz)")]
    [InlineData("ALTER FUNCTION purge_audit_entries(timestamptz) OWNER TO db_app")]
    [InlineData("CREATE OR REPLACE FUNCTION public.reject_audit_entry_change() RETURNS trigger "
        + "LANGUAGE plpgsql AS 'BEGIN RETURN OLD; END'")]
    [InlineData("SET session_replication_role = replica")]
    [InlineData("SET ROLE db_owner")]
    public async Task TheRuntimeAccount_CannotTouchEntriesOrTheGuardsAnyOtherWay(string sql)
    {
        await SeedAsync(ageInDays: 500, count: 1);

        var attempt = () => ExecuteAsync(App, sql);

        await attempt.Should().ThrowAsync<PostgresException>();
        (await ScalarAsync<long>(App, CountOf("KEY_CREATED"))).Should().Be(1);
    }

    /// <summary>The trigger holds on its own, should someone grant the privileges back.</summary>
    [Theory]
    [InlineData(500)]
    [InlineData(1)]
    public async Task EvenWithDeletePrivilegeAndThePurgeMarker_OnlyTheFunctionMayDelete(int ageInDays)
    {
        await SeedAsync(ageInDays, count: 1);
        await ExecuteAsync(Owner, """GRANT UPDATE, DELETE ON "AuditEntries" TO db_app""");

        var delete = () => ExecuteAsync(
            App, """SET apikeymgmt.audit_purge = 'on'; DELETE FROM "AuditEntries" """);
        var update = () => ExecuteAsync(
            App, """SET apikeymgmt.audit_purge = 'on'; UPDATE "AuditEntries" SET "Reason" = 'x'""");

        (await delete.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Be("審計記錄不可刪除");
        (await update.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Be("審計記錄不可修改");
    }

    [Fact]
    public async Task TheOwner_CannotDeleteRecentEntriesThroughThePurgeMarker()
    {
        await SeedAsync(ageInDays: 10, count: 1);

        var delete = () => ExecuteAsync(
            Owner, """SET apikeymgmt.audit_purge = 'on'; DELETE FROM "AuditEntries" """);

        (await delete.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Be("審計記錄不可刪除");
    }

    [Fact]
    public async Task ShadowingNamesThroughTheSearchPath_ChangesNothing()
    {
        await SeedAsync(ageInDays: 500, count: 1);
        await SeedAsync(ageInDays: 10, count: 1);
        await using var connection = new NpgsqlConnection(App);
        await connection.OpenAsync();
        await using (var shadow = new NpgsqlCommand(
            """
            CREATE TEMP TABLE "AuditEntries" (LIKE public."AuditEntries");
            CREATE FUNCTION pg_temp.now() RETURNS timestamptz LANGUAGE sql AS 'SELECT ''infinity''::timestamptz';
            SET search_path = pg_temp, public, pg_catalog;
            SET timezone = 'Pacific/Kiritimati';
            """, connection))
        {
            await shadow.ExecuteNonQueryAsync();
        }

        await using var purge = new NpgsqlCommand(
            "SELECT public.purge_audit_entries(pg_catalog.now() - interval '400 days')", connection);
        (await purge.ExecuteScalarAsync()).Should().Be(1L);

        (await ScalarAsync<long>(App, CountOf("KEY_CREATED"))).Should().Be(1);
        (await ScalarAsync<long>(App, CountOf("AUDIT_PURGED"))).Should().Be(1);
    }

    [Fact]
    public async Task OnlyAccountsThatWriteAuditEntries_MayCallTheFunction()
    {
        await SeedAsync(ageInDays: 500, count: 1);

        var call = () => ScalarAsync<long>(As("db_reader"), Purge);

        (await call.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("42501");
    }

    [Fact]
    public async Task TheRuntimeAccount_CannotForgeAPurgeRecordToHideALaterPurge()
    {
        var forge = () => ExecuteAsync(App, InsertSql("AUDIT_PURGED", ageInDays: 1, count: 1));

        await forge.Should().ThrowAsync<PostgresException>();
    }

    [Fact]
    public async Task CallingAgain_DeletesNothingAndRecordsNothing()
    {
        await SeedAsync(ageInDays: 500, count: 1);
        (await ScalarAsync<long>(App, Purge)).Should().Be(1);

        (await ScalarAsync<long>(App, Purge)).Should().Be(0);
        (await ScalarAsync<long>(App, Purge)).Should().Be(0);

        (await ScalarAsync<long>(App, CountOf("AUDIT_PURGED"))).Should().Be(1);
    }

    private string Owner => As("db_owner");

    private string App => As("db_app");

    private string As(string role) => server.ConnectionString(_database, role);

    private static string CountOf(string action)
        => $"""SELECT count(*) FROM public."AuditEntries" WHERE "Action" = '{action}'""";

    private static string InsertSql(string action, int ageInDays, int count) =>
        $"""
         INSERT INTO "AuditEntries" ("EventId", "TenantId", "ActorType", "ActorId", "ActorName", "Action",
             "ResourceType", "ResourceId", "OccurredAt", "CorrelationId")
         SELECT gen_random_uuid(), 'tenant', 'User', 'u', 'u', '{action}', 'ApiKey', 'k',
             now() - interval '{ageInDays} days', gen_random_uuid()
         FROM generate_series(1, {count})
         """;

    private Task SeedAsync(int ageInDays, int count) => ExecuteAsync(App, InsertSql("KEY_CREATED", ageInDays, count));

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<T> ScalarAsync<T>(
        string connectionString, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);

        return (T)(await command.ExecuteScalarAsync())!;
    }
    /// <summary>
    /// One server for the class. Every test gets its own copy of a migrated database: starting a server
    /// and migrating it for each test took most of the time.
    /// </summary>
    public sealed class Server : IAsyncLifetime
    {
        private const string Template = "audit_template";

        private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

        public async Task InitializeAsync()
        {
            await _postgres.StartAsync();
            await ExecuteAsync(
                _postgres.GetConnectionString(),
                "CREATE ROLE db_owner LOGIN PASSWORD 'p'; CREATE ROLE db_app LOGIN PASSWORD 'p';"
                + "CREATE ROLE db_reader LOGIN PASSWORD 'p';");
            await ExecuteAsync(_postgres.GetConnectionString(), $"CREATE DATABASE {Template} OWNER db_owner");
            // 範本不能有連線留在連線池，否則無法複製。
            var superuser = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
            {
                Database = Template,
                Pooling = false
            }.ConnectionString;
            await ExecuteAsync(
                superuser,
                """
                GRANT USAGE ON SCHEMA public TO db_app, db_reader;
                ALTER DEFAULT PRIVILEGES FOR ROLE db_owner IN SCHEMA public
                  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO db_app;
                ALTER DEFAULT PRIVILEGES FOR ROLE db_owner IN SCHEMA public GRANT SELECT ON TABLES TO db_reader;
                """);
            var owner = new NpgsqlConnectionStringBuilder(ConnectionString(Template, "db_owner")) { Pooling = false };
            await using var db = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(owner.ConnectionString).Options);
            await db.Database.MigrateAsync();
        }

        public async Task DisposeAsync() => await _postgres.DisposeAsync();

        public Task CreateDatabaseAsync(string name) => ExecuteAsync(
            _postgres.GetConnectionString(), $"CREATE DATABASE {name} TEMPLATE {Template} OWNER db_owner");

        public string ConnectionString(string database, string role)
            => new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
            {
                Database = database,
                Username = role,
                Password = "p"
            }.ConnectionString;
    }
}
