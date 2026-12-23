using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>
/// Delivered messages are kept 30 days and abandoned ones 90; anything still awaiting delivery stays.
/// </summary>
[Collection(MessagingTestGroup.Name)]
public class RetentionTests(MessagingFixture fixture)
{
    [Fact]
    public async Task Purge_RemovesOnlyDeliveredRowsOlderThanTheRetentionPeriod()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().ToUniversalTime();
        var old = now.AddDays(-31);
        var recent = now.AddDays(-29);
        var delivered = Message(old, processedAt: old);
        var deliveredRecently = Message(old, processedAt: recent);
        var pending = Message(old, processedAt: null);
        var deadLettered = Message(old, processedAt: null);
        deadLettered.DeadLetteredAt = old;
        deadLettered.DeadLetteredAt = now.AddDays(-91);
        var deliveredFromDeadLetter = Message(old, processedAt: old);
        deliveredFromDeadLetter.DeadLetteredAt = old;
        var abandoned = Message(old, processedAt: null);
        abandoned.DeadLetteredAt = now.AddDays(-91);
        abandoned.LastError = "[abandoned] broker down";
        var abandonedRecently = Message(old, processedAt: null);
        abandonedRecently.DeadLetteredAt = now.AddDays(-89);
        abandonedRecently.LastError = "[abandoned] broker down";
        db.OutboxMessages.AddRange(
            delivered, deliveredRecently, pending, deadLettered,
            deliveredFromDeadLetter, abandoned, abandonedRecently);
        var oldEvent = new ProcessedEvent("retention", Guid.NewGuid(), old);
        var recentEvent = new ProcessedEvent("retention", Guid.NewGuid(), recent);
        db.ProcessedEvents.AddRange(oldEvent, recentEvent);
        await db.SaveChangesAsync();

        await scope.ServiceProvider.GetRequiredService<DataRetention>().PurgeAsync();

        var messages = await db.OutboxMessages.AsNoTracking().Select(m => m.EventId).ToListAsync();
        messages.Should().NotContain([delivered.EventId, deliveredFromDeadLetter.EventId, abandoned.EventId]);
        messages.Should().Contain(
            [deliveredRecently.EventId, pending.EventId, deadLettered.EventId, abandonedRecently.EventId]);
        var events = await db.ProcessedEvents.AsNoTracking()
            .Where(e => e.Consumer == "retention").Select(e => e.EventId).ToListAsync();
        events.Should().Equal(recentEvent.EventId);

        // 留在表裡的待送列會被其他測試的 relay 撿走。
        await db.OutboxMessages
            .Where(m => m.EventId == pending.EventId || m.EventId == deadLettered.EventId
                        || m.EventId == abandonedRecently.EventId)
            .ExecuteDeleteAsync();
    }

    private static OutboxMessage Message(DateTimeOffset createdAt, DateTimeOffset? processedAt) => new()
    {
        EventId = Guid.NewGuid(),
        EventType = "RetentionProbe",
        AggregateId = "probe",
        OccurredAt = createdAt,
        Payload = "{}",
        CreatedAt = createdAt,
        ProcessedAt = processedAt
    };
}
