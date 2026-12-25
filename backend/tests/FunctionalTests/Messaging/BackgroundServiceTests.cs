using ApiKeyManagement.Audit.ProcessAuditExports;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.CompleteGracePeriod;
using ApiKeyManagement.KeyLifecycle.ExpireKey;
using ApiKeyManagement.Monitoring.CalculateUsageBaselines;
using ApiKeyManagement.Monitoring.EvaluateDetectionRules;
using ApiKeyManagement.Monitoring.EvaluateSecurityAlerts;
using ApiKeyManagement.Monitoring.RetryLockDeadLetters;
using ApiKeyManagement.SharedKernel.Domain;
using AwesomeAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>ADR-032 §4–5: background services only schedule; tests drive them with a short interval.</summary>
[Collection(MessagingTestGroup.Name)]
public class BackgroundServiceTests(MessagingFixture fixture)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private static readonly IOptions<BackgroundJobOptions> FastJobs = Options.Create(new BackgroundJobOptions
    {
        OutboxRelayInterval = TimeSpan.FromMilliseconds(20),
        KeyLifecycleInterval = TimeSpan.FromMilliseconds(20),
        AuditExportInterval = TimeSpan.FromMilliseconds(20),
        DetectionInterval = TimeSpan.FromMilliseconds(20),
        SecurityAlertInterval = TimeSpan.FromMilliseconds(20),
        BaselineCalculationInterval = TimeSpan.FromMilliseconds(20),
        DeadLetterRetryInterval = TimeSpan.FromMilliseconds(20)
    });

    [Fact]
    public async Task KeyLifecycleJobs_RunBothScansEveryRound_EvenWhenOneThrows()
    {
        var scans = new FakeScans();
        await using var services = new ServiceCollection()
            .AddSingleton<IExpireKeyScanHandler>(scans)
            .AddSingleton<ICompleteGracePeriodScanHandler>(scans)
            .BuildServiceProvider();
        using var job = new KeyLifecycleJobsBackgroundService(
            services.GetRequiredService<IServiceScopeFactory>(), FastJobs,
            NullLogger<KeyLifecycleJobsBackgroundService>.Instance);

        await job.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => Task.FromResult(scans is { ExpireRuns: >= 2, GraceRuns: >= 2 }));
        await job.StopAsync(CancellationToken.None).WaitAsync(Timeout);

        job.ExecuteTask!.IsCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task OutboxRelayJob_PublishesPendingRows()
    {
        var keyId = await SeedPendingEventAsync();
        using var job = CreateRelayJob(fixture.Factory.Services.GetRequiredService<IBusControl>());

        await job.StartAsync(CancellationToken.None);
        await WaitUntilAsync(async () => (await RowAsync(keyId)).ProcessedAt is not null);
        await job.StopAsync(CancellationToken.None).WaitAsync(Timeout);
    }

    [Fact]
    public async Task DeadLetterRetryJob_RecoversDeadLetteredRows()
    {
        var keyId = await SeedPendingEventAsync();
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages
                .Where(m => m.AggregateId == keyId.ToString())
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.DeadLetteredAt, DateTimeOffset.UtcNow));
        }

        using var job = new DeadLetterRetryBackgroundService(
            fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            fixture.Factory.Services.GetRequiredService<IBusControl>(), FastJobs,
            NullLogger<DeadLetterRetryBackgroundService>.Instance);

        await job.StartAsync(CancellationToken.None);
        await WaitUntilAsync(async () => (await RowAsync(keyId)).ProcessedAt is not null);
        await job.StopAsync(CancellationToken.None).WaitAsync(Timeout);
    }

    [Fact]
    public async Task DeadLetterRetryJob_StartedBeforeTheBusIsReady_DoesNotWaitAWholeInterval()
    {
        var keyId = await SeedPendingEventAsync();
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages
                .Where(m => m.AggregateId == keyId.ToString())
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.DeadLetteredAt, DateTimeOffset.UtcNow));
        }

        var bus = Bus.Factory.CreateUsingRabbitMq(cfg => cfg.Host(fixture.RabbitMqUri));
        using var job = new DeadLetterRetryBackgroundService(
            fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(), bus,
            Options.Create(new BackgroundJobOptions
            {
                DeadLetterRetryInterval = TimeSpan.FromHours(1),
                DeadLetterBusNotReadyDelay = TimeSpan.FromMilliseconds(20),
            }),
            NullLogger<DeadLetterRetryBackgroundService>.Instance);

        await job.StartAsync(CancellationToken.None);
        await Task.Delay(TimeSpan.FromMilliseconds(200));
        (await RowAsync(keyId)).ProcessedAt.Should().BeNull("the bus has not started");

        await bus.StartAsync().WaitAsync(Timeout);
        try
        {
            await WaitUntilAsync(async () => (await RowAsync(keyId)).ProcessedAt is not null);
        }
        finally
        {
            await job.StopAsync(CancellationToken.None).WaitAsync(Timeout);
            await bus.StopAsync().WaitAsync(Timeout);
        }
    }

    [Fact]
    public async Task OutboxRelayJob_WhileTheBusIsNotHealthy_DoesNotSpendAttempts()
    {
        var keyId = await SeedPendingEventAsync();
        // 從未啟動的 bus 等同 broker 連不上：不得因此把事件推進死信。
        using var job = CreateRelayJob(Bus.Factory.CreateUsingRabbitMq(cfg => cfg.Host(fixture.RabbitMqUri)));

        await job.StartAsync(CancellationToken.None);
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        await job.StopAsync(CancellationToken.None).WaitAsync(Timeout);

        var row = await RowAsync(keyId);
        row.ProcessedAt.Should().BeNull();
        row.Attempts.Should().Be(0);
    }

    [Fact]
    public async Task AuditExportJob_ProcessesPendingExportsEveryRound()
    {
        var exports = new FakeExports();
        await using var services = new ServiceCollection()
            .AddSingleton<IProcessAuditExportsHandler>(exports)
            .BuildServiceProvider();
        using var job = new AuditExportBackgroundService(
            services.GetRequiredService<IServiceScopeFactory>(), FastJobs,
            NullLogger<AuditExportBackgroundService>.Instance);

        await job.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => Task.FromResult(exports.Runs >= 2));
        await job.StopAsync(CancellationToken.None).WaitAsync(Timeout);
    }

    [Fact]
    public async Task DetectionJob_EvaluatesAndRetriesDeadLettersEveryRound_EvenWhenEvaluationThrows()
    {
        var detection = new FakeDetection();
        await using var services = new ServiceCollection()
            .AddSingleton<IEvaluateDetectionRulesHandler>(detection)
            .AddSingleton<IRetryLockDeadLettersHandler>(detection)
            .BuildServiceProvider();
        using var job = new DetectionBackgroundService(
            services.GetRequiredService<IServiceScopeFactory>(), FastJobs,
            NullLogger<DetectionBackgroundService>.Instance);

        await job.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => Task.FromResult(detection is { Evaluations: >= 2, Retries: >= 2 }));
        await job.StopAsync(CancellationToken.None).WaitAsync(Timeout);
    }

    [Fact]
    public async Task UsageBaselineJob_CalculatesEveryRound()
    {
        var calculation = new FakeCalculation();
        await using var services = new ServiceCollection()
            .AddSingleton<ICalculateUsageBaselinesHandler>(calculation)
            .BuildServiceProvider();
        using var job = new UsageBaselineBackgroundService(
            services.GetRequiredService<IServiceScopeFactory>(), FastJobs,
            NullLogger<UsageBaselineBackgroundService>.Instance);

        await job.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => Task.FromResult(calculation.Runs >= 2));
        await job.StopAsync(CancellationToken.None).WaitAsync(Timeout);
    }

    [Fact]
    public async Task SecurityAlertJob_EvaluatesEveryRound()
    {
        var alerts = new FakeSecurityAlerts();
        await using var services = new ServiceCollection()
            .AddSingleton<IEvaluateSecurityAlertsHandler>(alerts)
            .BuildServiceProvider();
        using var job = new SecurityAlertBackgroundService(
            services.GetRequiredService<IServiceScopeFactory>(), FastJobs,
            NullLogger<SecurityAlertBackgroundService>.Instance);

        await job.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => Task.FromResult(alerts.Runs >= 2));
        await job.StopAsync(CancellationToken.None).WaitAsync(Timeout);
    }

    [Theory]
    [InlineData(null, 12)]
    [InlineData("false", 0)]
    public void AddBackgroundJobs_IsEnabledUnlessConfiguredOff(string? enabled, int hostedServices)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["BackgroundJobs:Enabled"] = enabled })
            .Build();

        var services = new ServiceCollection().AddBackgroundJobs(configuration);

        services.Count(d => d.ServiceType == typeof(IHostedService)).Should().Be(hostedServices);
    }

    private OutboxRelayBackgroundService CreateRelayJob(IBusControl bus) => new(
        fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(), bus, FastJobs,
        NullLogger<OutboxRelayBackgroundService>.Instance);

    private async Task<Guid> SeedPendingEventAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.OutboxMessages.ExecuteDeleteAsync();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = "tenant-jobs" };
        var key = ctx.AddSeedKey($"key-{Guid.NewGuid():N}", withPolicy: false);
        await db.SaveChangesAsync();

        return key.Id;
    }

    private async Task<OutboxMessage> RowAsync(Guid keyId)
    {
        using var scope = fixture.Factory.Services.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages.AsNoTracking()
            .SingleAsync(m => m.AggregateId == keyId.ToString());
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!await condition())
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "the background service should have acted by now");
            await Task.Delay(20);
        }
    }

    private sealed class FakeSecurityAlerts : IEvaluateSecurityAlertsHandler
    {
        private int _runs;

        public int Runs => Volatile.Read(ref _runs);

        public Task<Result<EvaluateSecurityAlertsResponse, Failure>> HandleAsync(CancellationToken cancel = default)
        {
            Interlocked.Increment(ref _runs);
            var response = new EvaluateSecurityAlertsResponse(0)
            {
                Errors = [new TimeoutException("rule")],
                Warnings = ["full"],
            };
            return Task.FromResult<Result<EvaluateSecurityAlertsResponse, Failure>>(response);
        }
    }

    private sealed class FakeDetection : IEvaluateDetectionRulesHandler, IRetryLockDeadLettersHandler
    {
        private int _evaluations;
        private int _retries;

        public int Evaluations => Volatile.Read(ref _evaluations);
        public int Retries => Volatile.Read(ref _retries);

        Task<Result<EvaluateDetectionRulesResponse, Failure>> IEvaluateDetectionRulesHandler.HandleAsync(
            CancellationToken cancel)
        {
            Interlocked.Increment(ref _evaluations);
            // Redis 停擺時的行為：本輪記錄錯誤後略過。
            throw new InvalidOperationException("metrics unavailable");
        }

        Task<Result<RetryLockDeadLettersResponse, Failure>> IRetryLockDeadLettersHandler.HandleAsync(
            CancellationToken cancel)
        {
            Interlocked.Increment(ref _retries);
            return Task.FromResult<Result<RetryLockDeadLettersResponse, Failure>>(
                new RetryLockDeadLettersResponse(0));
        }
    }

    private sealed class FakeCalculation : ICalculateUsageBaselinesHandler
    {
        private int _runs;

        public int Runs => Volatile.Read(ref _runs);

        public Task<Result<CalculateUsageBaselinesResponse, Failure>> HandleAsync(CancellationToken cancel = default)
        {
            Interlocked.Increment(ref _runs);
            return Task.FromResult<Result<CalculateUsageBaselinesResponse, Failure>>(
                new CalculateUsageBaselinesResponse(0));
        }
    }

    private sealed class FakeExports : IProcessAuditExportsHandler
    {
        private int _runs;

        public int Runs => Volatile.Read(ref _runs);

        public Task<Result<ProcessAuditExportsResponse, Failure>> HandleAsync(CancellationToken cancel = default)
        {
            Interlocked.Increment(ref _runs);
            return Task.FromResult<Result<ProcessAuditExportsResponse, Failure>>(new ProcessAuditExportsResponse(0));
        }
    }

    private sealed class FakeScans : IExpireKeyScanHandler, ICompleteGracePeriodScanHandler
    {
        private int _expireRuns;
        private int _graceRuns;

        public int ExpireRuns => Volatile.Read(ref _expireRuns);
        public int GraceRuns => Volatile.Read(ref _graceRuns);

        Task<Result<ExpireKeyScanResponse, Failure>> IExpireKeyScanHandler.HandleAsync(CancellationToken cancel)
        {
            Interlocked.Increment(ref _expireRuns);
            throw new InvalidOperationException("scan failed");
        }

        Task<Result<CompleteGracePeriodScanResponse, Failure>> ICompleteGracePeriodScanHandler.HandleAsync(
            CancellationToken cancel)
        {
            Interlocked.Increment(ref _graceRuns);
            return Task.FromResult<Result<CompleteGracePeriodScanResponse, Failure>>(
                new CompleteGracePeriodScanResponse(0, []));
        }
    }
}
