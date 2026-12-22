using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.EvaluateDetectionRules;
using ApiKeyManagement.Monitoring.RetryLockDeadLetters;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TestInfrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>
/// The lock intent is stored with the alert, so a process that dies before locking loses nothing:
/// the cooldown would otherwise skip the key for the whole period.
/// </summary>
[Collection(MessagingTestGroup.Name)]
public class LockIntentTests(MessagingFixture fixture)
{
    private const string TenantId = "tenant-intent";

    private DateTimeOffset Now => fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();

    [Fact]
    public async Task CrashBetweenAlertAndLock_IsRecoveredByTheRetryJob()
    {
        var keyId = await DetectAndCrashAsync();

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.SecurityAlerts.CountAsync(a => a.KeyId == keyId)).Should().Be(1);
            (await db.LockRequestDeadLetters.SingleAsync(d => d.KeyId == keyId)).CompletedAt.Should().BeNull();
        }

        await RetryWhenDueAsync(keyId);

        await using var after = fixture.Factory.Services.CreateAsyncScope();
        var stored = after.ServiceProvider.GetRequiredService<AppDbContext>();
        (await stored.ApiKeys.SingleAsync(k => k.Id == keyId)).Status.Should().Be(ApiKeyStatus.Locked);
        (await stored.LockRequestDeadLetters.SingleAsync(d => d.KeyId == keyId)).CompletedAt.Should().NotBeNull();
        CriticalNotificationsFor(keyId).Should().Be(0, "the lock never ran out of retries");
    }

    [Fact]
    public async Task RecoveredIntentThatKeepsFailing_IsEscalatedOnce()
    {
        var keyId = await DetectAndCrashAsync();
        var faults = fixture.Factory.Services.GetRequiredService<KeyLockFaults>();
        faults.Fail(keyId);

        for (var attempt = 1; attempt <= 2; attempt++)
            await RetryWhenDueAsync(keyId);
        CriticalNotificationsFor(keyId).Should().Be(0);

        for (var attempt = 3; attempt <= 5; attempt++)
            await RetryWhenDueAsync(keyId);
        CriticalNotificationsFor(keyId).Should().Be(1);

        faults.Recover(keyId);
        await RetryWhenDueAsync(keyId);
    }

    private int CriticalNotificationsFor(Guid keyId)
        => ((RecordingNotificationSender)fixture.Factory.Services.GetRequiredService<INotificationSender>()).Sent
            .Count(n => n.Data.GetValueOrDefault("keyId") == keyId.ToString() && n.Data.GetValueOrDefault("severity") == "Critical");

    /// <summary>Raises a lock alert for a fresh key, with a lock step that throws.</summary>
    private async Task<Guid> DetectAndCrashAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = TenantId };
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var key = ctx.AddSeedKey($"key-{Guid.NewGuid():N}");
        var rule = DetectionRule.Create(
            $"rule-{Guid.NewGuid():N}",
            RuleCondition.Create(new RuleConditionInput(
                "AUTH_FAILURE_RATE", "PT5M", "GT", new ThresholdInput("static", 50, null, null))).Value,
            RuleAction.Lock, TimeSpan.FromMinutes(15), Now);
        db.DetectionRules.Add(rule);
        await db.SaveChangesAsync();

        var handler = ActivatorUtilities.CreateInstance<EvaluateDetectionRulesHandler>(
            scope.ServiceProvider, new FailingAttempts(key.Id, Now), new CrashingLockService());
        var round = () => handler.HandleAsync();
        await round.Should().ThrowAsync<OperationCanceledException>();

        // 規則只服務這次偵測；留著啟用會影響同一資料庫的其他測試。
        await db.DetectionRules.Where(r => r.Id == rule.Id).ExecuteDeleteAsync();

        return key.Id;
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

    private sealed class CrashingLockService : IKeyLockService
    {
        public Task<Result<KeyLockOutcome, Failure>> LockAsync(
            KeyLockRequest request, CancellationToken cancel = default)
            => Task.FromException<Result<KeyLockOutcome, Failure>>(new OperationCanceledException("process stopped"));
    }
}
