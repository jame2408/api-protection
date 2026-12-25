using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.NotifyKeyLeak;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Outbox → RabbitMQ → monitoring consumer → notification of a leaked key.</summary>
[Collection(MessagingTestGroup.Name)]
public class KeyLeakNotificationTests(MessagingFixture fixture)
{
    private const string TenantId = "tenant-leak";
    private const string ConsumerId = "consumer-leak";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task RelayedLeak_NotifiesSecurityAdminAndTheConsumer()
    {
        var keyId = await SeedLeakedKeyAsync();

        await RelayAsync();
        var sent = await WaitForNotificationsAsync(keyId, count: 2);
        await WaitForProcessedAsync(keyId);

        sent.Should().OnlyContain(n => n.TenantId == TenantId && n.Data["severity"] == "Critical");
        sent.Select(n => n.Data["recipientRole"]).Should().BeEquivalentTo("SecurityAdmin", "Consumer");
        sent.Single(n => n.Data["recipientRole"] == "Consumer").Data["consumerId"].Should().Be(ConsumerId);

        // 重複投遞同一事件：以 eventId 去重。
        using var scope = fixture.Factory.Services.CreateScope();
        var message = await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages.AsNoTracking()
            .SingleAsync(m => m.AggregateId == keyId.ToString());
        var redelivery = await scope.ServiceProvider.GetRequiredService<INotifyKeyLeakHandler>()
            .HandleAsync(OutboxRelay.ToEnvelope(message));

        redelivery.Value.Notified.Should().BeFalse();
        SentFor(keyId).Should().HaveCount(2);
    }

    private async Task WaitForProcessedAsync(Guid keyId)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (true)
        {
            using var scope = fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var message = await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.AggregateId == keyId.ToString());
            if (await db.ProcessedEvents.AnyAsync(e => e.EventId == message.EventId && e.Consumer == "monitoring"))
                return;

            DateTime.UtcNow.Should().BeBefore(deadline, "the consumer should have finished by now");
            await Task.Delay(100);
        }
    }

    private IReadOnlyList<Notification> SentFor(Guid keyId)
        => [.. ((RecordingNotificationSender)fixture.Factory.Services.GetRequiredService<INotificationSender>()).Sent
            .Where(n => n.Data.GetValueOrDefault("keyId") == keyId.ToString())];

    private async Task<Guid> SeedLeakedKeyAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = TenantId };
        var key = ctx.AddSeedKey($"key-{Guid.NewGuid():N}", consumerId: ConsumerId, withPolicy: false);
        await db.SaveChangesAsync();
        await db.OutboxMessages.ExecuteDeleteAsync();

        key.NotifyLeakDetected();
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

    private async Task<IReadOnlyList<Notification>> WaitForNotificationsAsync(Guid keyId, int count)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (SentFor(keyId).Count < count)
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "the consumer should have handled the event by now");
            await Task.Delay(100);
        }

        return SentFor(keyId);
    }
}
