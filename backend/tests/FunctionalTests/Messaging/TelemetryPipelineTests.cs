using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Telemetry;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>validate-key → buffer → Redis sorted set and the ApiKeyUsage table.</summary>
[Collection(MessagingTestGroup.Name)]
public class TelemetryPipelineTests(MessagingFixture fixture)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task ValidateKey_RecordsAttemptsOfTheIdentifiedKeyAndTouchesLastUsedAt()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = "tenant-telemetry" };
        var key = ctx.AddSeedKey($"key-{Guid.NewGuid():N}");
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.SaveChangesAsync();
        var now = fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreateKeyValidatorToken());

        await ValidateAsync(client, ctx.SeededRawKeys.Values.Single(), "seed:read");
        await ValidateAsync(client, ctx.SeededRawKeys.Values.Single(), "seed:write");
        await fixture.Factory.Services.FlushTelemetryAsync();

        var samples = await fixture.Factory.Services.GetRequiredService<IUsageMetricsStore>()
            .ReadSamplesAsync(key.Id, now.AddMinutes(-1), now).ToListAsync();
        samples.Select(s => s.Success).Should().BeEquivalentTo([true, false]);
        samples.Should().OnlyContain(s => s.TenantId == "tenant-telemetry" && s.SourceIp == "10.0.0.7");
        var stored = await db.ApiKeyUsage.AsNoTracking().SingleAsync(u => u.KeyId == key.Id);
        stored.LastUsedAt.Should().Be(now);
    }

    [Fact]
    public async Task ValidateKey_DoesNotMakeAConcurrentRevocationConflict()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = "tenant-busy-key" };
        var seeded = ctx.AddSeedKey($"key-{Guid.NewGuid():N}");
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreateKeyValidatorToken());

        using var operatorScope = fixture.Factory.Services.CreateScope();
        var repository = operatorScope.ServiceProvider.GetRequiredService<IApiKeyRepository>();
        var loaded = await repository.GetByIdAsync(seeded.Id, seeded.TenantId);
        await ValidateAsync(client, ctx.SeededRawKeys.Values.Single(), "seed:read");
        await fixture.Factory.Services.FlushTelemetryAsync();
        loaded!.Revoke("incident", new Actor(ActorType.User, "admin", "Admin"));
        var revoke = () => repository.UpdateAsync(loaded);

        await revoke.Should().NotThrowAsync("traffic must not block an emergency revocation");
    }

    [Fact]
    public async Task StoppingTheJob_WritesWhatIsStillBuffered()
    {
        using var job = CreateJob(fixture.Factory.Services);
        var first = Record(fixture.Factory.Services);
        await job.StartAsync(CancellationToken.None);
        // 第一輪寫完後要一小時才有下一輪：之後進佇列的只能靠停止時寫入。
        await Eventually.UntilAsync(() => IsWrittenAsync(first), "the first round runs at start");
        await Task.Delay(TimeSpan.FromMilliseconds(200));
        var keyId = Record(fixture.Factory.Services);

        await job.StopAsync(CancellationToken.None).WaitAsync(Timeout);

        (await IsWrittenAsync(keyId)).Should().BeTrue();
    }

    [Fact]
    public async Task StoppingTheJob_DuringABatch_FinishesThatBatch()
    {
        await fixture.Factory.Services.FlushTelemetryAsync();
        using var job = CreateJob(fixture.Factory.Services);
        var keyId = Record(fixture.Factory.Services);
        Task stopping;
        await using (await LockMinuteCountsAsync())
        {
            await job.StartAsync(CancellationToken.None);
            await Eventually.UntilAsync(IsAWriteBlockedAsync, "the batch waits for the lock");

            stopping = job.StopAsync(CancellationToken.None);
            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }

        await stopping.WaitAsync(Timeout);

        (await IsWrittenAsync(keyId)).Should().BeTrue();
    }

    [Fact]
    public async Task StoppingTheJob_WhileTheCountsCannotBeWritten_EndsWithinItsBudget()
    {
        await fixture.Factory.Services.FlushTelemetryAsync();
        using var job = CreateJob(fixture.Factory.Services, TimeSpan.FromMilliseconds(500));
        var keyId = Record(fixture.Factory.Services);
        await using (await LockMinuteCountsAsync())
        {
            await job.StartAsync(CancellationToken.None);
            await Eventually.UntilAsync(IsAWriteBlockedAsync, "the batch waits for the lock");

            // 短於預設的 10 秒：證明停止受設定的時限約束。
            await job.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(8));
        }

        (await IsWrittenAsync(keyId)).Should().BeFalse("the job gave up on it");
    }

    [Fact]
    public async Task StoppingTheJob_WhileRedisDoesNotAnswer_StillWritesTheDatabase()
    {
        // 接受連線但從不回應。
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        await using var host = fixture.Factory.WithWebHostBuilder(builder => builder.UseSetting(
            "Redis:ConnectionString", $"127.0.0.1:{port},connectTimeout=200,asyncTimeout=60000"));
        using var job = CreateJob(host.Services, TimeSpan.FromSeconds(2));
        var keyId = Record(host.Services);
        await job.StartAsync(CancellationToken.None);

        await job.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(8));

        (await IsWrittenAsync(keyId)).Should().BeTrue();
    }

    private static ValidationTelemetryBackgroundService CreateJob(IServiceProvider host, TimeSpan? budget = null) => new(
        host.GetRequiredService<IServiceScopeFactory>(),
        Options.Create(new BackgroundJobOptions { TelemetryFlushInterval = TimeSpan.FromHours(1) }),
        NullLogger<ValidationTelemetryBackgroundService>.Instance)
    {
        ShutdownBudget = budget ?? TimeSpan.FromSeconds(10),
    };

    private static Guid Record(IServiceProvider host)
    {
        var keyId = Guid.NewGuid();
        var now = host.GetRequiredService<TimeProvider>().GetUtcNow();
        host.GetRequiredService<IValidationTelemetry>()
            .Record(new ValidationAttempt(keyId, "tenant-stopping", "10.0.0.7", now, Success: true));

        return keyId;
    }

    /// <summary>Counted and marked as used: the two database writes of a batch.</summary>
    private async Task<bool> IsWrittenAsync(Guid keyId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        return await db.UsageMinuteBuckets.AnyAsync(b => b.KeyId == keyId)
            && await db.ApiKeyUsage.AnyAsync(u => u.KeyId == keyId);
    }

    /// <summary>Holds back the per-minute counts until disposed.</summary>
    private async Task<IAsyncDisposable> LockMinuteCountsAsync()
    {
        var connection = new NpgsqlConnection(fixture.PostgresConnectionString);
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand(
            """LOCK TABLE "UsageMinuteBuckets" IN EXCLUSIVE MODE""", connection, transaction);
        await command.ExecuteNonQueryAsync();

        // 關閉連線即回復交易、放掉鎖。
        return connection;
    }

    private async Task<bool> IsAWriteBlockedAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.PostgresConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """SELECT count(*) FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND query LIKE '%INSERT INTO "UsageMinuteBuckets"%'""",
            connection);

        return (long)(await command.ExecuteScalarAsync())! > 0;
    }

    private static async Task ValidateAsync(HttpClient client, string apiKey, string scope)
    {
        var response = await client.PostAsJsonAsync(
            "/api/internal/v1/validate-key",
            new { apiKey, sourceIp = "10.0.0.7", requestedScope = scope, environment = "Production" });
        response.EnsureSuccessStatusCode();
    }
}
