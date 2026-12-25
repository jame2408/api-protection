using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.TrackKeyLifecycle;
using AwesomeAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>I4 end to end: outbox → RabbitMQ → monitoring consumer → baseline.</summary>
[Collection(MessagingTestGroup.Name)]
public class BaselineConsumerTests(MessagingFixture fixture)
{
    private const string TenantId = "tenant-baseline";

    [Fact]
    public async Task RelayedKeyCreated_StartsABaselineOnce()
    {
        var keyId = await SeedKeyAsync();

        await RelayAsync();
        await WaitForBaselineAsync(keyId);

        // 重複投遞同一事件：以 eventId 去重。
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var message = await db.OutboxMessages.AsNoTracking()
            .SingleAsync(m => m.AggregateId == keyId.ToString() && m.EventType == "KeyCreated");
        var redelivery = await scope.ServiceProvider.GetRequiredService<ITrackKeyLifecycleHandler>()
            .HandleAsync(OutboxRelay.ToEnvelope(message));

        redelivery.Value.Applied.Should().BeFalse();
        (await db.ProcessedEvents.CountAsync(e => e.EventId == message.EventId)).Should().Be(1);
    }

    private async Task<Guid> SeedKeyAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.OutboxMessages.ExecuteDeleteAsync();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = TenantId };
        var key = ctx.AddSeedKey($"key-{Guid.NewGuid():N}", withPolicy: false);
        await db.SaveChangesAsync();

        return key.Id;
    }

    private async Task RelayAsync()
    {
        var bus = fixture.Factory.Services.GetRequiredService<IBusControl>();
        // 佇列宣告前發佈的訊息會直接被丟棄。
        await Eventually.UntilAsync(
            () => Task.FromResult(bus.CheckHealth().Status == BusHealthStatus.Healthy),
            "the bus should have started by now");

        // 發佈失敗後的退避要靠時鐘前進才會再試；host 的時鐘是凍結的。
        var clock = new ManualTimeProvider();
        await Eventually.UntilAsync(
            async () =>
            {
                using var scope = fixture.Factory.Services.CreateScope();
                var relay = ActivatorUtilities.CreateInstance<OutboxRelay>(scope.ServiceProvider, clock);
                var published = await relay.RelayPendingAsync();
                clock.Advance(TimeSpan.FromMinutes(5));

                return published > 0;
            },
            "the event should have been published by now");
    }

    private Task WaitForBaselineAsync(Guid keyId)
        => Eventually.UntilAsync(
            async () =>
            {
                using var scope = fixture.Factory.Services.CreateScope();

                return await scope.ServiceProvider.GetRequiredService<AppDbContext>().UsageBaselines
                    .AnyAsync(b => b.Id == keyId);
            },
            "the consumer should have handled the event by now");
}
