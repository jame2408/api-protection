using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.TrackKeyLifecycle;
using FluentAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>I4 end to end: outbox → RabbitMQ → monitoring consumer → baseline.</summary>
[Collection(MessagingTestGroup.Name)]
public class BaselineConsumerTests(MessagingFixture fixture)
{
    private const string TenantId = "tenant-baseline";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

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
        var deadline = DateTime.UtcNow + Timeout;
        var bus = fixture.Factory.Services.GetRequiredService<IBusControl>();
        while (bus.CheckHealth().Status != BusHealthStatus.Healthy)
        {
            // 佇列宣告前發佈的訊息會直接被丟棄。
            DateTime.UtcNow.Should().BeBefore(deadline, "the bus should have started by now");
            await Task.Delay(100);
        }

        while (true)
        {
            using var scope = fixture.Factory.Services.CreateScope();
            if (await scope.ServiceProvider.GetRequiredService<OutboxRelay>().RelayPendingAsync() > 0)
                return;

            DateTime.UtcNow.Should().BeBefore(deadline, "the event should have been published by now");
            await Task.Delay(100);
        }
    }

    private async Task WaitForBaselineAsync(Guid keyId)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (true)
        {
            using var scope = fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (await db.UsageBaselines.AnyAsync(b => b.Id == keyId))
                return;

            DateTime.UtcNow.Should().BeBefore(deadline, "the consumer should have handled the event by now");
            await Task.Delay(100);
        }
    }
}
