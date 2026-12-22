using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.TrackKeyLifecycle;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using FluentAssertions;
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

    [Given(@"Key Lifecycle 發布 KeyCreated 事件，keyId 為 ""([^""]*)""")]
    public async Task GivenKeyCreatedPublished(string alias)
    {
        await SeedKeyAsync(alias);
        await CaptureEventAsync("KeyCreated");
    }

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

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private async Task SeedKeyAsync(string alias)
    {
        _ctx.CurrentTenantId = TenantId;
        _keyId = _ctx.AddSeedKey(alias).Id;
        await Db.SaveChangesAsync();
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
