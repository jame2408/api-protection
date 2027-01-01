using System.Net.Http.Headers;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TestInfrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Reqnroll;
using Respawn;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>
/// Reqnroll lifecycle hooks for the FunctionalTests assembly.
///
/// Container lifecycle:
///   [BeforeTestRun]  — start PostgreSQL + RabbitMQ containers once, build WebApplicationFactory
///   [AfterTestRun]   — stop and dispose containers
///
/// Scenario lifecycle:
///   [BeforeScenario] — create HttpClient + DI scope, set on ScenarioContext
///   [AfterScenario]  — reset DB via Respawn, dispose HttpClient + DI scope
/// </summary>
[Binding]
public class TestHooks
{
    // --- Assembly-scoped (static) resources ---
    private static PostgreSqlContainer _postgres = null!;
    private static RabbitMqContainer _rabbitmq = null!;
    private static RedisContainer _redis = null!;
    private static ApiKeyManagementWebApplicationFactory _factory = null!;
    private static Respawner _respawner = null!;
    private static NpgsqlConnection _resetConnection = null!;

    public static ApiKeyManagementWebApplicationFactory Factory => _factory;
    public static string PostgresConnectionString => _postgres.GetConnectionString();

    // 啟用 AI 代理人的主機，與預設主機共用容器；第一個需要它的場景才建立。
    private static WebApplicationFactory<Program>? _agentFactory;

    private static WebApplicationFactory<Program> AgentFactory => _agentFactory ??= _factory.WithWebHostBuilder(
        builder =>
        {
            builder.UseSetting("Jwt:AgentClients:0", TestTokenFactory.AgentClient);
            builder.UseSetting("Jwt:HumanClients:0", TestTokenFactory.HumanClient);
        });

    // 同一個主機，另開管理 API 限速。
    private static WebApplicationFactory<Program>? _rateLimitedAgentFactory;

    private static WebApplicationFactory<Program> RateLimitedAgentFactory =>
        _rateLimitedAgentFactory ??= AgentFactory.WithWebHostBuilder(
            builder => builder.UseSetting("ManagementRateLimit:Enabled", "true"));

    // --- Scenario-scoped (injected) ---
    private readonly FunctionalTestContext _context;

    public TestHooks(FunctionalTestContext context)
    {
        _context = context;
    }

    // -------------------------------------------------------------------------
    // Test Run lifecycle
    // -------------------------------------------------------------------------

    [BeforeTestRun]
    public static async Task StartInfrastructureAsync()
    {
        _postgres = new PostgreSqlBuilder("postgres:17-alpine")
            .Build();

        _rabbitmq = new RabbitMqBuilder("rabbitmq:4-alpine")
            .Build();

        _redis = new RedisBuilder("redis:7-alpine")
            .Build();

        await Task.WhenAll(_postgres.StartAsync(), _rabbitmq.StartAsync(), _redis.StartAsync());

        _factory = new ApiKeyManagementWebApplicationFactory(
            _postgres.GetConnectionString(),
            _rabbitmq.GetConnectionString(),
            _redis.GetConnectionString());

        // Run EF Core migrations
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();

        // Initialise Respawn checkpoint
        _resetConnection = new NpgsqlConnection(_postgres.GetConnectionString());
        await _resetConnection.OpenAsync();
        _respawner = await Respawner.CreateAsync(_resetConnection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.Postgres,
            // TRUNCATE 被 WORM trigger 擋下，另外清（見 ClearAuditEntriesAsync）。
            TablesToIgnore = [new Respawn.Graph.Table("AuditEntries")]
        });
    }

    [AfterTestRun]
    public static async Task StopInfrastructureAsync()
    {
        await _factory.DisposeAsync();
        await _resetConnection.DisposeAsync();
        await Task.WhenAll(
            _postgres.DisposeAsync().AsTask(),
            _rabbitmq.DisposeAsync().AsTask(),
            _redis.DisposeAsync().AsTask());
    }

    // replica 角色下使用者 trigger 不觸發；需要 superuser，只有測試容器這樣連線。
    private static async Task ClearAuditEntriesAsync()
    {
        await using var command = new NpgsqlCommand(
            """
            SET session_replication_role = replica;
            DELETE FROM "AuditEntries";
            SET session_replication_role = DEFAULT;
            """,
            _resetConnection);
        await command.ExecuteNonQueryAsync();
    }

    // -------------------------------------------------------------------------
    // Scenario lifecycle
    // -------------------------------------------------------------------------

    [BeforeScenario]
    public void SetupScenario()
    {
        _context.Client = _factory.CreateClient();
        _context.ServiceScope = _factory.Services.CreateScope();

        // ADR-024 §5: default actor is SecurityAdmin so existing scenarios stay green under
        // enforced auth without change; scenarios that need a different actor (Consumer,
        // TenantAdmin, System) override this via an explicit Given step that re-issues the
        // token from TestTokenFactory and re-sets this header.
        _context.AuthToken = TestTokenFactory.CreateSecurityAdminToken();
        _context.Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _context.AuthToken);
    }

    // 排在上面之後，換掉用戶端與 DI scope。
    [BeforeScenario("agents", Order = 20000)]
    public void UseAgentHost() => Use(AgentFactory);

    [BeforeScenario("agent-rate-limit", Order = 30000)]
    public void UseRateLimitedAgentHost() => Use(RateLimitedAgentFactory);

    private void Use(WebApplicationFactory<Program> host)
    {
        _context.Client.Dispose();
        _context.ServiceScope!.Dispose();
        _context.Client = host.CreateClient();
        _context.ServiceScope = host.Services.CreateScope();
        _context.AuthenticateAs(_context.AuthToken);
    }

    [AfterScenario]
    public async Task TeardownScenarioAsync()
    {
        _context.ServiceScope?.Dispose();

        // 先排空行程內的遙測通道再清 Redis，避免上一個場景的嘗試滲進下一個。
        await _factory.Services.FlushTelemetryAsync();
        if (_agentFactory is not null)
            await _agentFactory.Services.FlushTelemetryAsync();
        await _redis.ExecAsync(["redis-cli", "flushall"]);

        // Reset DB to clean state between scenarios
        await _respawner.ResetAsync(_resetConnection);
        await ClearAuditEntriesAsync();

        _context.Client.Dispose();
        if (_context.Response is not null)
            _context.Response.Dispose();
    }
}
