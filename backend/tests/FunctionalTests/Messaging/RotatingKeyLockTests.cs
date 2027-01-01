using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.EvaluateDetectionRules;
using ApiKeyManagement.Monitoring.RetryLockDeadLetters;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>A rotating key is still usable, so a lock that cannot apply must not pass for done.</summary>
[Collection(MessagingTestGroup.Name)]
public class RotatingKeyLockTests(MessagingFixture fixture)
{
    private const string TenantId = "tenant-rotating";

    private DateTimeOffset Now => fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();

    [Fact]
    public async Task Lock_OfARotatingKey_ReportsItAndLeavesTheKeyUntouched()
    {
        var keyId = await SeedRotatingKeyAsync();
        using var scope = fixture.Factory.Services.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IKeyLockService>().LockAsync(Request(keyId));

        result.Value.Should().Be(KeyLockOutcome.KeyRotating);
        await ShouldStillBeRotatingAsync(keyId);
    }

    [Fact]
    public async Task LockRequest_ForARotatingKey_IsAnsweredKeyRotating()
    {
        var keyId = await SeedRotatingKeyAsync();
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreateKeyLockerToken());

        using var response = await client.PostAsJsonAsync($"/internal/keys/{keyId}/lock", Request(keyId));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).Should().Contain("\"KEY_ROTATING\"");
    }

    [Fact]
    public async Task Detection_OfARotatingKey_AlertsThatItNeedsManualRevocation()
    {
        var keyId = await SeedRotatingKeyAsync();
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
            scope.ServiceProvider, new FailingAttempts(TenantId, keyId, Now));
        var result = await handler.HandleAsync();

        await db.DetectionRules.Where(r => r.Id == rule.Id).ExecuteDeleteAsync();
        result.IsSuccess.Should().BeTrue();
        (await db.LockRequestDeadLetters.AnyAsync(d => d.KeyId == keyId && d.CompletedAt == null))
            .Should().BeFalse("retrying cannot lock a rotating key");
        ShouldHaveAlertedOnce(keyId);
        await ShouldStillBeRotatingAsync(keyId);
    }

    [Fact]
    public async Task QueuedLock_OfAKeyThatStartedRotating_AlertsAndStopsRetrying()
    {
        var keyId = await SeedRotatingKeyAsync();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var intent = LockRequestDeadLetter.From(Request(keyId), Now.AddMinutes(-5));
        db.LockRequestDeadLetters.Add(intent);
        await db.SaveChangesAsync();

        await scope.ServiceProvider.GetRequiredService<IRetryLockDeadLettersHandler>().HandleAsync();

        (await db.LockRequestDeadLetters.AsNoTracking().SingleAsync(d => d.KeyId == keyId))
            .CompletedAt.Should().NotBeNull();
        ShouldHaveAlertedOnce(keyId);
    }

    private void ShouldHaveAlertedOnce(Guid keyId)
        => ((RecordingNotificationSender)fixture.Factory.Services.GetRequiredService<INotificationSender>()).Sent
            .Where(n => n.Data.GetValueOrDefault("keyId") == keyId.ToString())
            .Should().ContainSingle()
            .Which.Should().Match<Notification>(n =>
                n.Data["severity"] == "Critical" && n.Message.Contains("grace period"));

    private async Task ShouldStillBeRotatingAsync(Guid keyId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.ApiKeys.SingleAsync(k => k.Id == keyId)).Status.Should().Be(ApiKeyStatus.Rotating);
    }

    private async Task<Guid> SeedRotatingKeyAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = TenantId };
        var key = ctx.AddSeedKey($"key-{Guid.NewGuid():N}", status: ApiKeyStatus.Rotating);
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        return key.Id;
    }

    private KeyLockRequest Request(Guid keyId) => new(
        TenantId, keyId, "rule", "High", "reason", Now, JsonSerializer.SerializeToElement(new { }));
}
