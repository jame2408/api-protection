using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.Monitoring.CalculateUsageBaselines;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.TrackKeyLifecycle;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

/// <summary>
/// The envelope is built from the outbox row the key aggregate really produced; it is handed to
/// the handler directly instead of travelling through the relay and RabbitMQ.
/// </summary>
[Binding]
public class UsageBaselineSteps(FunctionalTestContext ctx)
{
    private const string TenantId = "tenant-A";

    private static readonly Actor Admin = new(ActorType.User, "security-admin-1", "security-admin-1");

    private const int PausedMinutes = 60;

    private readonly FunctionalTestContext _ctx = ctx;
    private DomainEventEnvelope? _event;
    private Guid _keyId;

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    private static IServiceProvider Host => TestHooks.Factory.Services;

    private static DateTimeOffset FrozenNow => Host.GetRequiredService<TimeProvider>().GetUtcNow();

    // -------------------------------------------------------------------------
    // Given
    // -------------------------------------------------------------------------

    [Given(@"""([^""]*)"" 的 baseline 更新已暫停")]
    public async Task GivenPausedBaseline(string alias)
    {
        await GivenExistingBaseline(alias);
        var key = await Db.ApiKeys.SingleAsync(k => k.Id == _keyId);
        key.Lock("rule", "anomaly", JsonSerializer.SerializeToElement(new { }));
        var baseline = await Db.UsageBaselines.SingleAsync(b => b.Id == _keyId);
        baseline.Pause(FrozenNow.AddMinutes(-PausedMinutes).ToUniversalTime());
        await Db.SaveChangesAsync();
    }

    [Given(@"Key Lifecycle 發布 KeyCreated 事件，keyId 為 ""([^""]*)""")]
    public async Task GivenKeyCreatedPublished(string alias)
    {
        await SeedKeyAsync(alias);
        await CaptureEventAsync("KeyCreated");
    }

    [Given(@"""([^""]*)"" 已有 UsageBaseline")]
    public async Task GivenExistingBaseline(string alias)
    {
        await SeedKeyAsync(alias);
        var baseline = UsageBaseline.Start(_keyId, TenantId, FrozenNow.AddDays(-8));
        baseline.Recalculate(1, 2, FrozenNow.AddHours(-1));
        Db.UsageBaselines.Add(baseline);
        await Db.SaveChangesAsync();
    }

    [Given(@"Key Lifecycle 發布 KeyRevoked 事件，keyId 為 ""([^""]*)""")]
    public Task GivenKeyRevokedPublished(string alias)
        => PublishFromKeyAsync(alias, "KeyRevoked", key => key.Revoke("compromised", Admin));

    [Given(@"Key Lifecycle 發布 KeyLocked 事件，keyId 為 ""([^""]*)""")]
    public Task GivenKeyLockedPublished(string alias) => PublishFromKeyAsync(
        alias, "KeyLocked", key => key.Lock("rule", "anomaly", JsonSerializer.SerializeToElement(new { })));

    [Given(@"Key Lifecycle 發布 KeyUnlocked 事件，keyId 為 ""([^""]*)""")]
    public Task GivenKeyUnlockedPublished(string alias)
        => PublishFromKeyAsync(alias, "KeyUnlocked", key => key.Unlock(Admin));

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"Monitoring 接收到事件")]
    public async Task WhenMonitoringReceivesTheEvent()
    {
        await using var scope = Host.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<ITrackKeyLifecycleHandler>();
        var result = await handler.HandleAsync(_event!);
        result.IsSuccess.Should().BeTrue();
    }

    // -------------------------------------------------------------------------
    // Then
    // -------------------------------------------------------------------------

    [Then(@"系統為 ""([^""]*)"" 建立 UsageBaseline，標記為觀察期")]
    public async Task ThenBaselineIsObserving(string alias)
    {
        var baseline = await ReadBaselineAsync(alias);

        baseline.Status.Should().Be(BaselineStatus.Observing);
        baseline.TenantId.Should().Be(TenantId);
        baseline.ObservationStartedAt.Should().BeCloseTo(_event!.OccurredAt, TimeSpan.FromMilliseconds(1));
        baseline.P95RequestRate.Should().BeNull();
    }

    [Then(@"開始收集原始指標資料")]
    public async Task ThenUsageIsCollected()
    {
        var telemetry = Host.GetRequiredService<IValidationTelemetry>();
        telemetry.Record(new ValidationAttempt(_keyId, TenantId, "10.0.0.1", FrozenNow, Success: true));
        telemetry.Record(new ValidationAttempt(_keyId, TenantId, "10.0.0.1", FrozenNow, Success: false));
        await Host.FlushTelemetryAsync();
        // 第二批要累加到同一分鐘，而不是覆蓋。
        telemetry.Record(new ValidationAttempt(_keyId, TenantId, "10.0.0.1", FrozenNow, Success: true));
        await Host.FlushTelemetryAsync();

        var bucket = await Db.UsageMinuteBuckets.AsNoTracking().SingleAsync(b => b.KeyId == _keyId);
        bucket.MinuteStart.Should().Be(UsageMinuteBucket.MinuteOf(FrozenNow));
        bucket.Requests.Should().Be(3);
    }

    [Then(@"系統停止 ""([^""]*)"" 的 baseline 計算")]
    public async Task ThenBaselineStops(string alias)
        => (await ReadBaselineAsync(alias)).Status.Should().Be(BaselineStatus.Archived);

    [Then(@"歸檔既有 baseline 資料")]
    public async Task ThenBaselineDataIsKept()
    {
        var baseline = await Db.UsageBaselines.AsNoTracking().SingleAsync(b => b.Id == _keyId);

        baseline.AvgRequestRate.Should().Be(1);
        baseline.P95RequestRate.Should().Be(2);
    }

    [Then(@"系統暫停 ""([^""]*)"" 的 baseline 更新（鎖定期間流量不納入計算）")]
    public async Task ThenBaselineIsPaused(string alias)
    {
        (await ReadBaselineAsync(alias)).Status.Should().Be(BaselineStatus.Paused);

        // 鎖定期間的大量流量跑過一輪計算後，基線維持原值。
        await SeedTrafficAsync(minutes: 600, requestsPerMinute: 6000);
        await CalculateAsync();

        var baseline = await ReadBaselineAsync(alias);
        baseline.AvgRequestRate.Should().Be(1);
        baseline.P95RequestRate.Should().Be(2);
    }

    [Then(@"系統恢復 ""([^""]*)"" 的 baseline 計算")]
    public async Task ThenBaselineResumes(string alias)
    {
        // 暫停期間預設為 Active 的基線要回到 Active。
        (await ReadBaselineAsync(alias)).Status.Should().Be(BaselineStatus.Active);

        // 一週中暫停的那一小時流量異常大，計算結果只反映其餘時間。
        const int weekMinutes = 7 * 24 * 60;
        var until = UsageMinuteBucket.MinuteOf(FrozenNow);
        Db.UsageMinuteBuckets.AddRange(Enumerable.Range(1, weekMinutes).Select(i => new UsageMinuteBucket(
            _keyId, until.AddMinutes(-i), i <= PausedMinutes ? 600_000 : 180)));
        await Db.SaveChangesAsync();
        await CalculateAsync();

        var baseline = await ReadBaselineAsync(alias);
        baseline.AvgRequestRate.Should().BeApproximately(3, 1e-9);
        baseline.P95RequestRate.Should().Be(3);
        baseline.LastCalculatedAt.Should().Be(FrozenNow);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private async Task SeedKeyAsync(string alias)
    {
        _ctx.CurrentTenantId = TenantId;
        _keyId = _ctx.AddSeedKey(alias).Id;
        await Db.SaveChangesAsync();
    }

    // 走 aggregate 自己的狀態轉移，事件內容與 production 相同。
    private async Task PublishFromKeyAsync(string alias, string eventType, Action<ApiKey> transition)
    {
        var key = await Db.ApiKeys.SingleAsync(k => k.Id == _ctx.SeededKeys[alias]);
        transition(key);
        await Db.SaveChangesAsync();
        await CaptureEventAsync(eventType);
    }

    private async Task SeedTrafficAsync(int minutes, long requestsPerMinute)
    {
        var until = UsageMinuteBucket.MinuteOf(FrozenNow);
        Db.UsageMinuteBuckets.AddRange(Enumerable.Range(1, minutes)
            .Select(i => new UsageMinuteBucket(_keyId, until.AddMinutes(-i), requestsPerMinute)));
        await Db.SaveChangesAsync();
    }

    private static async Task CalculateAsync()
    {
        await using var scope = Host.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ICalculateUsageBaselinesHandler>()
            .HandleAsync();
        result.IsSuccess.Should().BeTrue();
    }

    private async Task CaptureEventAsync(string eventType)
    {
        var message = await Db.OutboxMessages.AsNoTracking()
            .SingleAsync(m => m.EventType == eventType && m.AggregateId == _keyId.ToString());
        _event = OutboxRelay.ToEnvelope(message);
    }

    private async Task<UsageBaseline> ReadBaselineAsync(string alias)
        => await Db.UsageBaselines.AsNoTracking().SingleAsync(b => b.Id == _ctx.SeededKeys[alias]);
}
