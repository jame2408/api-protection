using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.EvaluateDetectionRules;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

/// <summary>
/// Detection engine scenarios: telemetry goes through the real recording and Redis write path,
/// then one detection round is run.
/// </summary>
[Binding]
public class DetectionEngineSteps(FunctionalTestContext ctx)
{
    private const string TenantId = "tenant-A";

    private readonly FunctionalTestContext _ctx = ctx;
    private string _lockTarget = string.Empty;

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    private static IServiceProvider Host => TestHooks.Factory.Services;

    private static KeyLockFaults Faults => Host.GetRequiredService<KeyLockFaults>();

    private static DateTimeOffset FrozenNow => Host.GetRequiredService<TimeProvider>().GetUtcNow();

    // -------------------------------------------------------------------------
    // Given
    // -------------------------------------------------------------------------

    [Given(@"偵測規則 ""([^""]*)"" 為啟用狀態：metric (\w+), window (\d+)min, operator (\w+), threshold (\d+)(?:%|km), action (\w+)")]
    public Task GivenActiveRule(
        string name, string metric, int window, string @operator, int threshold, string action)
        => SeedRuleAsync(name, metric, window, @operator, new ThresholdInput("static", threshold, null, null), action);

    [Given(@"偵測規則 ""([^""]*)"" 為啟用狀態：metric (\w+), window (\d+)min, operator (\w+), threshold baseline (P95|AVG) × (\d+), action (\w+)")]
    public Task GivenActiveBaselineRule(
        string name, string metric, int window, string @operator, string baseline, int multiplier, string action)
        => SeedRuleAsync(
            name, metric, window, @operator, new ThresholdInput("baseline", null, multiplier, baseline), action);

    [Given(@"金鑰 ""([^""]*)"" 的 baseline P95 請求速率為 (\d+) RPS")]
    public async Task GivenBaseline(string alias, int rate)
    {
        await SeedKeyAsync(alias);
        var baseline = UsageBaseline.Start(_ctx.SeededKeys[alias], TenantId, FrozenNow.AddDays(-8));
        baseline.Recalculate(rate / 2d, rate, FrozenNow);
        Db.UsageBaselines.Add(baseline);
        await Db.SaveChangesAsync();
    }

    // 配合前一個 Given 的 10 分鐘規則窗口灌入實際筆數。
    [Given(@"""([^""]*)"" 當前請求速率為 (\d+) RPS（超過 P95 × 3 = 300）")]
    public async Task GivenCurrentRate(string alias, int rate)
    {
        const int windowSeconds = 600;
        foreach (var chunk in Enumerable.Range(0, rate * windowSeconds).Chunk(50_000))
        {
            await RecordAsync(
                alias,
                chunk.Select(i => (
                    Age: TimeSpan.FromSeconds(i % windowSeconds),
                    SourceIp: "10.0.0.1",
                    Success: true)));
        }
    }

    // 只給門檻的場景沿用第一條場景的其餘條件。
    [Given(@"偵測規則 ""([^""]*)"" 為啟用狀態：threshold (\d+)%")]
    public Task GivenActiveFailureRateRule(string name, int threshold)
        => GivenActiveRule(name, "AUTH_FAILURE_RATE", 5, "GT", threshold, "Lock");

    [Given(@"偵測規則 ""([^""]*)"" 的 cooldown 為 (\d+) 分鐘")]
    public Task GivenRuleWithCooldown(string name, int cooldown)
        => SeedRuleAsync(
            name, "AUTH_FAILURE_RATE", 5, "GT", new ThresholdInput("static", 50, null, null), "Lock", cooldown);

    [Given(@"""([^""]*)"" 在 (\d+) 分鐘前已對 ""([^""]*)"" 觸發過 Alert")]
    public async Task GivenEarlierAlert(string ruleName, int minutesAgo, string alias)
    {
        await SeedKeyAsync(alias);
        var rule = await Db.DetectionRules.SingleAsync(r => r.Name == ruleName);
        Db.SecurityAlerts.Add(SecurityAlert.Raise(
            TenantId, rule.Id, _ctx.SeededKeys[alias], Severity.High,
            new AlertDetails("AUTH_FAILURE_RATE", 50, 65, TimeSpan.FromMinutes(5)),
            FrozenNow.AddMinutes(-minutesAgo)));
        await Db.SaveChangesAsync();
    }

    // 金鑰已由前一個 Given seed，只補超過門檻的嘗試。
    [Given(@"""([^""]*)"" 的驗證失敗率仍超過閾值")]
    public Task GivenFailureRateStillAboveThreshold(string alias) => RecordFailureRateAsync(alias, 5, 65);

    [Given(@"偵測規則 ""([^""]*)"" 的 isActive 為 false")]
    public async Task GivenInactiveRule(string name)
    {
        await GivenActiveFailureRateRule(name, 50);
        var rule = await Db.DetectionRules.SingleAsync(r => r.Name == name);
        rule.SetActive(false, DateTimeOffset.UtcNow);
        await Db.SaveChangesAsync();
    }

    [Given(@"金鑰 ""([^""]*)"" 的驗證失敗率超過閾值")]
    public async Task GivenFailureRateAboveThreshold(string alias)
    {
        await SeedKeyAsync(alias);
        await RecordFailureRateAsync(alias, 5, 65);
    }

    [Given(@"金鑰 ""([^""]*)"" 在過去 (\d+) 分鐘內驗證失敗率為 (\d+)%")]
    public async Task GivenFailureRate(string alias, int minutes, int percent)
    {
        await SeedKeyAsync(alias);
        await RecordFailureRateAsync(alias, minutes, percent);
    }

    private Task RecordFailureRateAsync(string alias, int minutes, int percent)
    {
        const int total = 20;
        return RecordAsync(
            alias,
            Enumerable.Range(0, total).Select(i => (
                Age: TimeSpan.FromSeconds(i * minutes * 60 / total),
                SourceIp: "10.0.0.1",
                Success: i >= total * percent / 100)));
    }

    [Given(@"金鑰 ""([^""]*)"" 在 (\d+) 分鐘內從台北和紐約發出請求（距離 > 500km）")]
    public async Task GivenRequestsFromTwoCities(string alias, int minutes)
    {
        await SeedKeyAsync(alias);
        await RecordAsync(
            alias,
            [
                (TimeSpan.FromSeconds(minutes * 60 / 2), "203.0.113.10", true),
                (TimeSpan.Zero, "198.51.100.20", true),
            ]);
    }

    [Given(@"Detection Engine 觸發 Lock action 對 ""([^""]*)""")]
    public async Task GivenEngineWillLock(string alias)
    {
        await GivenActiveFailureRateRule("high-failure-rate", 50);
        await GivenFailureRateAboveThreshold(alias);
        _lockTarget = alias;
    }

    [Given(@"Key Lifecycle LockKey API 連續 3 次回傳錯誤")]
    public void GivenLockKeyFails() => Faults.Fail(_ctx.SeededKeys[_lockTarget]);

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"Detection Engine 評估規則")]
    public static async Task WhenDetectionEngineEvaluates()
    {
        await using var scope = Host.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IEvaluateDetectionRulesHandler>().HandleAsync();
        result.IsSuccess.Should().BeTrue();
    }

    [When(@"Detection Engine 重試 3 次（指數退避）均失敗")]
    public async Task WhenAllRetriesFail()
    {
        await WhenDetectionEngineEvaluates();

        // 首次呼叫加上 3 次重試。
        Faults.FailedCalls(_ctx.SeededKeys[_lockTarget]).Should().Be(4);
    }

    // -------------------------------------------------------------------------
    // Then
    // -------------------------------------------------------------------------

    [Then(@"系統建立 SecurityAlert，status 為 Open，關聯 ""([^""]*)"" 和 ""([^""]*)""")]
    public async Task ThenAlertRaisedFor(string alias, string ruleName)
    {
        var alert = await Db.SecurityAlerts.AsNoTracking().SingleAsync();
        var rule = await Db.DetectionRules.AsNoTracking().SingleAsync(r => r.Name == ruleName);

        alert.Status.Should().Be(AlertStatus.Open);
        alert.KeyId.Should().Be(_ctx.SeededKeys[alias]);
        alert.RuleId.Should().Be(rule.Id);
        alert.TenantId.Should().Be(TenantId);
        alert.DetectedAt.Should().Be(FrozenNow);
    }

    [Then(@"系統建立 SecurityAlert，status 為 Open")]
    public async Task ThenAlertRaised()
    {
        var alert = await Db.SecurityAlerts.AsNoTracking().SingleAsync();

        alert.Status.Should().Be(AlertStatus.Open);
        _ctx.SeededKeys.Values.Should().Contain(alert.KeyId);
    }

    [Then(@"系統發送通知給 Security Admin")]
    public async Task ThenSecurityAdminNotified()
    {
        var alert = await Db.SecurityAlerts.AsNoTracking().SingleAsync();
        var sender = (RecordingNotificationSender)Host.GetRequiredService<INotificationSender>();

        sender.Sent.Should().ContainSingle(n => n.Data.GetValueOrDefault("alertId") == alert.Id.ToString())
            .Which.Data["recipientRole"].Should().Be("SecurityAdmin");
    }

    [Then(@"系統呼叫 Key Lifecycle LockKey（I6），鎖定 ""([^""]*)""")]
    public async Task ThenKeyIsLocked(string alias)
    {
        var key = await Db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == _ctx.SeededKeys[alias]);
        var alert = await Db.SecurityAlerts.AsNoTracking().SingleAsync();

        key.Status.Should().Be(ApiKeyStatus.Locked);
        key.LockRuleId.Should().Be(alert.RuleId.ToString());
    }

    [Then(@"系統發布 AnomalyDetected 事件")]
    public async Task ThenAnomalyDetectedPublished()
    {
        var alert = await Db.SecurityAlerts.AsNoTracking().SingleAsync();
        var payload = await OutboxPayloadAsync("AnomalyDetected", alert);

        payload.GetProperty("alertId").GetGuid().Should().Be(alert.Id);
        payload.GetProperty("keyId").GetGuid().Should().Be(alert.KeyId);
        payload.GetProperty("ruleId").GetGuid().Should().Be(alert.RuleId);
        payload.GetProperty("severity").GetString().Should().Be(alert.Severity.ToString());
        payload.GetProperty("details").GetProperty("actual").GetDouble().Should().Be(alert.Details.Actual);
    }

    [Then(@"系統發布 ImpossibleTravelDetected 事件")]
    public async Task ThenImpossibleTravelPublished()
    {
        var alert = await Db.SecurityAlerts.AsNoTracking().SingleAsync();
        var payload = await OutboxPayloadAsync("ImpossibleTravelDetected", alert);

        payload.GetProperty("keyId").GetGuid().Should().Be(alert.KeyId);
        payload.GetProperty("severity").GetString().Should().Be("Critical");
        payload.GetProperty("locations").EnumerateArray().Select(l => l.GetProperty("city").GetString())
            .Should().Equal("Taipei", "New York");
        payload.GetProperty("travelDistance").GetDouble().Should().BeApproximately(12_500, 100);
        payload.GetProperty("timeDelta").GetString().Should().Be("PT30S");
        (await Db.OutboxMessages.AsNoTracking().AnyAsync(m => m.EventType == "AnomalyDetected"))
            .Should().BeFalse();
    }

    [Then(@"不建立 SecurityAlert，不執行任何 action")]
    public async Task ThenNothingHappens()
    {
        (await Db.SecurityAlerts.AsNoTracking().AnyAsync()).Should().BeFalse();
        (await Db.ApiKeys.AsNoTracking().ToListAsync())
            .Should().NotBeEmpty().And.OnlyContain(k => k.Status == ApiKeyStatus.Active);
    }

    [Then(@"不為 ""([^""]*)"" 建立新的 SecurityAlert（cooldown 期間內）")]
    public async Task ThenNoNewAlert(string alias)
    {
        var keyId = _ctx.SeededKeys[alias];
        (await Db.SecurityAlerts.AsNoTracking().CountAsync(a => a.KeyId == keyId)).Should().Be(1);
    }

    [Then(@"""([^""]*)"" 被跳過，不建立任何 Alert")]
    public async Task ThenRuleSkipped(string name)
    {
        (await Db.DetectionRules.AsNoTracking().SingleAsync(r => r.Name == name)).IsActive.Should().BeFalse();
        await ThenNothingHappens();
    }

    [Then(@"該鎖定請求進入 DLQ")]
    public async Task ThenLockRequestIsDeadLettered()
    {
        var keyId = _ctx.SeededKeys[_lockTarget];
        var deadLetter = await Db.LockRequestDeadLetters.AsNoTracking().SingleAsync();
        var alert = await Db.SecurityAlerts.AsNoTracking().SingleAsync();

        deadLetter.KeyId.Should().Be(keyId);
        deadLetter.RuleId.Should().Be(alert.RuleId.ToString());
        deadLetter.TenantId.Should().Be(TenantId);
        deadLetter.CompletedAt.Should().BeNull();
        (await Db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == keyId))
            .Status.Should().Be(ApiKeyStatus.Active);
    }

    [Then(@"系統發出 Critical 等級告警")]
    public void ThenCriticalNotificationSent()
    {
        var keyId = _ctx.SeededKeys[_lockTarget].ToString();
        var sender = (RecordingNotificationSender)Host.GetRequiredService<INotificationSender>();

        sender.Sent.Should().ContainSingle(n => n.Data.GetValueOrDefault("keyId") == keyId)
            .Which.Data["severity"].Should().Be("Critical");
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private async Task<JsonElement> OutboxPayloadAsync(string eventType, SecurityAlert alert)
    {
        var message = await Db.OutboxMessages.AsNoTracking().SingleAsync(m => m.EventType == eventType);
        message.AggregateId.Should().Be(alert.Id.ToString());
        message.TenantId.Should().Be(TenantId);

        using var doc = JsonDocument.Parse(message.Payload);
        return doc.RootElement.Clone();
    }

    private async Task SeedRuleAsync(
        string name, string metric, int window, string @operator, ThresholdInput threshold, string action,
        int cooldown = 30)
    {
        var condition = RuleCondition.Create(new RuleConditionInput(metric, $"PT{window}M", @operator, threshold));
        Db.DetectionRules.Add(DetectionRule.Create(
            name, condition.Value, RuleWire.Actions[action], TimeSpan.FromMinutes(cooldown), FrozenNow));
        await Db.SaveChangesAsync();
    }

    private async Task SeedKeyAsync(string alias)
    {
        _ctx.CurrentTenantId = TenantId;
        _ctx.AddSeedKey(alias);
        await Db.SaveChangesAsync();
    }

    private async Task RecordAsync(
        string alias, IEnumerable<(TimeSpan Age, string SourceIp, bool Success)> attempts)
    {
        var telemetry = Host.GetRequiredService<IValidationTelemetry>();
        foreach (var (age, sourceIp, success) in attempts)
        {
            telemetry.Record(new ValidationAttempt(
                _ctx.SeededKeys[alias], TenantId, sourceIp, FrozenNow - age, success));
        }

        await Host.FlushTelemetryAsync();
    }
}
