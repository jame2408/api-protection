using System.Text.Json;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>
/// Delivered messages are kept 30 days; anything never delivered stays, abandoned ones included.
/// </summary>
[Collection(MessagingTestGroup.Name)]
public class RetentionTests(MessagingFixture fixture)
{
    [Fact]
    public async Task Purge_RemovesOnlyDeliveredRows_NeverAnEventThatHasNotReachedTheAuditLog()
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
        deadLettered.DeadLetteredAt = now.AddDays(-91);
        var deliveredFromDeadLetter = Message(old, processedAt: old);
        deliveredFromDeadLetter.DeadLetteredAt = old;
        var abandoned = Message(old, processedAt: null);
        abandoned.DeadLetteredAt = now.AddDays(-400);
        abandoned.LastError = "[abandoned] broker down";
        db.OutboxMessages.AddRange(
            delivered, deliveredRecently, pending, deadLettered,
            deliveredFromDeadLetter, abandoned);
        var oldEvent = new ProcessedEvent("retention", Guid.NewGuid(), old);
        var recentEvent = new ProcessedEvent("retention", Guid.NewGuid(), recent);
        db.ProcessedEvents.AddRange(oldEvent, recentEvent);
        await db.SaveChangesAsync();

        await scope.ServiceProvider.GetRequiredService<DataRetention>().PurgeAsync();

        var messages = await db.OutboxMessages.AsNoTracking().Select(m => m.EventId).ToListAsync();
        messages.Should().NotContain([delivered.EventId, deliveredFromDeadLetter.EventId]);
        messages.Should().Contain(
            [deliveredRecently.EventId, pending.EventId, deadLettered.EventId, abandoned.EventId]);
        var events = await db.ProcessedEvents.AsNoTracking()
            .Where(e => e.Consumer == "retention").Select(e => e.EventId).ToListAsync();
        events.Should().Equal(recentEvent.EventId);

        // 留在表裡的待送列會被其他測試的 relay 撿走。
        await db.OutboxMessages
            .Where(m => m.EventId == pending.EventId || m.EventId == deadLettered.EventId
                        || m.EventId == abandoned.EventId)
            .ExecuteDeleteAsync();
    }

    [Fact]
    public async Task Purge_RemovesOnlySecurityAlertsResolvedBeforeTheEventRetention()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().ToUniversalTime();
        await db.SecurityAlertSettings.ExecuteDeleteAsync();
        await db.SecurityEventAlerts.ExecuteDeleteAsync();
        var expired = Alert("expired", now.AddDays(-300), resolvedAt: now.AddDays(-186));
        var recent = Alert("recent", now.AddDays(-300), resolvedAt: now.AddDays(-184));
        var unresolved = Alert("unresolved", now.AddDays(-300), resolvedAt: null);
        db.SecurityEventAlerts.AddRange(expired, recent, unresolved);
        await db.SaveChangesAsync();

        await scope.ServiceProvider.GetRequiredService<DataRetention>().PurgeAsync();

        (await db.SecurityEventAlerts.AsNoTracking().Select(a => a.Target).ToListAsync())
            .Should().BeEquivalentTo("recent", "unresolved");
        await db.SecurityEventAlerts.ExecuteDeleteAsync();
    }

    [Fact]
    public async Task Purge_ResolvesAlertsThatHaveBeenQuietForSevenDays()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().ToUniversalTime();
        await db.SecurityEventAlerts.ExecuteDeleteAsync();
        var open = Alert("open", now.AddDays(-8), resolvedAt: null);
        var acknowledged = Alert("acknowledged", now.AddDays(-8), resolvedAt: null);
        acknowledged.Acknowledge("admin", now.AddDays(-8)).IsSuccess.Should().BeTrue();
        var active = Alert("active", now.AddDays(-6), resolvedAt: null);
        db.SecurityEventAlerts.AddRange(open, acknowledged, active);
        await db.SaveChangesAsync();

        await scope.ServiceProvider.GetRequiredService<DataRetention>().PurgeAsync();

        var alerts = await db.SecurityEventAlerts.AsNoTracking().ToDictionaryAsync(a => a.Target);
        foreach (var quiet in new[] { alerts["open"], alerts["acknowledged"] })
        {
            (quiet.Status, quiet.ResolvedBy, quiet.Resolution, quiet.ResolvedAt, quiet.NotificationPending)
                .Should().Be((AlertStatus.Resolved, "system", "7 天沒有再發生，系統自動結案", now, false));
        }

        (alerts["active"].Status, alerts["active"].NotificationPending).Should().Be((AlertStatus.Open, true));
        await db.SecurityEventAlerts.ExecuteDeleteAsync();
    }

    // 佐證裡有來源 IP；待處理的鎖定要求不能丟，所以到期只清掉佐證。
    [Fact]
    public async Task Purge_DropsFinishedLockRequests_AndTheEvidenceOfOldPendingOnes()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().ToUniversalTime();
        await db.LockRequestDeadLetters.ExecuteDeleteAsync();
        await db.Database.ExecuteSqlRawAsync("""DELETE FROM "PlatformSettings" """);
        var days = (await scope.ServiceProvider.GetRequiredService<IPlatformSettingsReader>().ReadAsync())
            .SecurityEventRetentionDays;
        var oldDone = LockRequest(now.AddDays(-(days + 100)));
        oldDone.Complete(now.AddDays(-(days + 1)));
        var recentDone = LockRequest(now.AddDays(-(days - 1)));
        recentDone.Complete(now.AddDays(-(days - 1)));
        var oldPending = LockRequest(now.AddDays(-(days + 1)));
        var recentPending = LockRequest(now.AddDays(-(days - 1)));
        db.LockRequestDeadLetters.AddRange(oldDone, recentDone, oldPending, recentPending);
        await db.SaveChangesAsync();

        await scope.ServiceProvider.GetRequiredService<DataRetention>().PurgeAsync();

        var left = await db.LockRequestDeadLetters.AsNoTracking().ToDictionaryAsync(d => d.Id);
        left.Keys.Should().BeEquivalentTo([recentDone.Id, oldPending.Id, recentPending.Id]);
        left[oldPending.Id].Evidence.Should().Be("{}");
        left[oldPending.Id].CompletedAt.Should().BeNull("the key still has to be locked");
        left[recentPending.Id].Evidence.Should().Contain("203.0.113.7");
        await db.LockRequestDeadLetters.ExecuteDeleteAsync();
    }

    private static LockRequestDeadLetter LockRequest(DateTimeOffset createdAt) => LockRequestDeadLetter.From(
        new KeyLockRequest(
            "tenant", Guid.NewGuid(), "rule", "Critical", "Detection rule triggered", createdAt,
            JsonSerializer.SerializeToElement(new { sourceIp = "203.0.113.7" })),
        createdAt);

    private static SecurityEventAlert Alert(string target, DateTimeOffset raisedAt, DateTimeOffset? resolvedAt)
    {
        var alert = SecurityEventAlert.Raise(
            new SecurityAlertRule("KEY_GUESSING", true, 50, 5),
            new TargetActivity(target, 0, 50, 50, raisedAt, raisedAt, null), raisedAt, raisedAt);
        if (resolvedAt is { } at)
            alert.Resolve("admin", "done", at).IsSuccess.Should().BeTrue();

        return alert;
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
