using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.EvaluateDetectionRules;
using ApiKeyManagement.Monitoring.NotifyKeyLeak;
using ApiKeyManagement.Monitoring.RetryLockDeadLetters;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.TestInfrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>A notification that did not get through is tried again, not forgotten.</summary>
[Collection(MessagingTestGroup.Name)]
public class NotificationFailureTests(MessagingFixture fixture)
{
    private const string TenantId = "tenant-undelivered";

    private DateTimeOffset Now => fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();

    private RecordingNotificationSender Sender
        => (RecordingNotificationSender)fixture.Factory.Services.GetRequiredService<INotificationSender>();

    [Fact]
    public async Task RotatingKeyWarning_ThatFailsOnDetection_IsSentOnceByALaterRetry()
    {
        var keyId = await SeedKeyAsync(ApiKeyStatus.Rotating);

        using (Sender.FailWhen(About(keyId)))
        {
            await DetectAsync(keyId);
            (await IntentAsync(keyId)).CompletedAt.Should().BeNull("the warning has not reached anyone");
            await RetryWhenDueAsync(keyId);
            (await IntentAsync(keyId)).CompletedAt.Should().BeNull();
        }

        await RetryWhenDueAsync(keyId);
        await RetryWhenDueAsync(keyId);

        (await IntentAsync(keyId)).CompletedAt.Should().NotBeNull();
        SentFor(keyId).Should().ContainSingle();
    }

    [Fact]
    public async Task ExhaustedLockAlert_ThatFailsOnDetection_IsSentByTheNextRetry()
    {
        var keyId = await SeedKeyAsync(ApiKeyStatus.Active);
        var faults = fixture.Factory.Services.GetRequiredService<KeyLockFaults>();
        faults.Fail(keyId);

        using (Sender.FailWhen(About(keyId)))
        {
            await DetectAsync(keyId);
            (await IntentAsync(keyId)).EscalatedAt.Should().BeNull();
        }

        await RetryWhenDueAsync(keyId);
        await RetryWhenDueAsync(keyId);

        SentFor(keyId).Should().ContainSingle().Which.Data["severity"].Should().Be("Critical");
        (await IntentAsync(keyId)).EscalatedAt.Should().NotBeNull();

        faults.Recover(keyId);
        await RetryWhenDueAsync(keyId);
    }

    [Fact]
    public async Task LeakNotification_ThatMissesOneRecipient_FailsAndStaysUnprocessed()
    {
        var keyId = Guid.NewGuid();
        var envelope = new DomainEventEnvelope(
            Guid.NewGuid(), "KeyLeakNotificationRequested", keyId.ToString(), "ApiKey", TenantId, Now, 1,
            Guid.NewGuid(), null, EventActor.System, EventContext.None,
            JsonSerializer.SerializeToElement(new { consumerId = "consumer-1" }));

        using (Sender.FailWhen(n => About(keyId)(n) && n.Data["recipientRole"] == "SecurityAdmin"))
        {
            (await NotifyAsync(envelope)).IsFailure.Should().BeTrue();
        }

        var retried = await NotifyAsync(envelope);

        retried.Value.Notified.Should().BeTrue("the failed attempt must not count as processed");
        SentFor(keyId).Select(n => n.Data["recipientRole"]).Should().Contain("SecurityAdmin");
    }

    private async Task<SharedKernel.Domain.Result<NotifyKeyLeakResponse, SharedKernel.Domain.Failure>> NotifyAsync(
        DomainEventEnvelope envelope)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<INotifyKeyLeakHandler>().HandleAsync(envelope);
    }

    private static Func<Notification, bool> About(Guid keyId)
        => n => n.Data.GetValueOrDefault("keyId") == keyId.ToString();

    private IReadOnlyList<Notification> SentFor(Guid keyId) => [.. Sender.Sent.Where(About(keyId))];

    private async Task<Guid> SeedKeyAsync(ApiKeyStatus status)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = TenantId };
        var key = ctx.AddSeedKey($"key-{Guid.NewGuid():N}", status: status);
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        return key.Id;
    }

    private async Task DetectAsync(Guid keyId)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rule = DetectionRule.Create(
            $"rule-{Guid.NewGuid():N}",
            RuleCondition.Create(new RuleConditionInput(
                "AUTH_FAILURE_RATE", "PT5M", "GT", new ThresholdInput("static", 50, null, null))).Value,
            RuleAction.Lock, TimeSpan.FromMinutes(15), Now);
        // 引擎會評估所有啟用中的規則；其他測試留下的規則會多送通知。
        await db.DetectionRules.ExecuteDeleteAsync();
        db.DetectionRules.Add(rule);
        await db.SaveChangesAsync();

        var handler = ActivatorUtilities.CreateInstance<EvaluateDetectionRulesHandler>(
            scope.ServiceProvider, new FailingAttempts(keyId, Now));
        var result = await handler.HandleAsync();

        await db.DetectionRules.Where(r => r.Id == rule.Id).ExecuteDeleteAsync();
        result.IsSuccess.Should().BeTrue();
    }

    private async Task<LockRequestDeadLetter> IntentAsync(Guid keyId)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .LockRequestDeadLetters.AsNoTracking().SingleAsync(d => d.KeyId == keyId);
    }

    private async Task RetryWhenDueAsync(Guid keyId)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var due = Now.AddSeconds(-30).ToUniversalTime();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .LockRequestDeadLetters.Where(d => d.KeyId == keyId)
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.LastAttemptAt, due));

        var result = await scope.ServiceProvider.GetRequiredService<IRetryLockDeadLettersHandler>().HandleAsync();
        result.IsSuccess.Should().BeTrue();
    }

    private sealed class FailingAttempts(Guid keyId, DateTimeOffset now) : IUsageMetricsStore
    {
        public Task<IReadOnlyList<Guid>> GetActiveKeyIdsAsync(
            DateTimeOffset since, CancellationToken cancel = default)
            => Task.FromResult<IReadOnlyList<Guid>>([keyId]);

        public Task<IReadOnlyList<UsageSample>> GetSamplesAsync(
            Guid id, DateTimeOffset since, DateTimeOffset until, CancellationToken cancel = default)
            => Task.FromResult<IReadOnlyList<UsageSample>>(
                [.. Enumerable.Range(0, 10).Select(_ => new UsageSample(TenantId, "10.0.0.1", now, false))]);
    }
}
