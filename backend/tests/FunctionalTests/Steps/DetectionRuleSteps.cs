using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

[Binding]
public class DetectionRuleSteps(FunctionalTestContext ctx)
{
    private const string RulesUrl = "/api/v1/admin/detection-rules";

    private readonly FunctionalTestContext _ctx = ctx;
    private readonly Dictionary<string, Guid> _ruleIds = [];

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    // -------------------------------------------------------------------------
    // Given
    // -------------------------------------------------------------------------

    [Given(@"沒有名為 ""(.*)"" 的偵測規則")]
    public static void GivenNoRuleNamed(string name)
    {
        // no-op: rule is absent from DB by default
    }

    [Given(@"已存在名為 ""(.*)"" 的偵測規則")]
    public async Task GivenRuleNamed(string name)
    {
        Db.DetectionRules.Add(SeedRule(name));
        await Db.SaveChangesAsync();
    }

    [Given(@"偵測規則 ""([^""]*)"" 存在")]
    public Task GivenRuleExists(string alias) => SeedRuleAsync(alias);

    [Given(@"偵測規則 ""([^""]*)"" 存在，threshold 為 (\d+)%")]
    public Task GivenRuleExistsWithThreshold(string alias, int threshold) => SeedRuleAsync(alias, threshold);

    [Given(@"偵測規則 ""([^""]*)"" 存在，isActive 為 (true|false)")]
    public Task GivenRuleExistsWithActivation(string alias, bool isActive)
        => SeedRuleAsync(alias, isActive: isActive);

    [Given(@"偵測規則 ""([^""]*)"" 不存在")]
    public void GivenRuleDoesNotExist(string alias)
    {
        _ruleIds[alias] = Guid.NewGuid();
    }

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"Security Admin 建立偵測規則：name ""(.*)"", metric (\w+), window (\d+)min, operator (\w+), threshold (\d+)%, action (\w+), cooldown (\d+)min")]
    public Task WhenSecurityAdminCreatesRule(
        string name, string metric, int window, string @operator, int threshold, string action, int cooldown)
        => PostRuleAsync(RuleBody(
            name, metric, $"PT{window}M", @operator, threshold, action, $"PT{cooldown}M"));

    // 以下場景各只違反一個欄位，其餘取合法值。
    [When(@"Security Admin 建立偵測規則，name 為空")]
    public Task WhenSecurityAdminCreatesUnnamedRule() => PostRuleAsync(ValidRuleBody(name: string.Empty));

    [When(@"Security Admin 建立名為 ""(.*)"" 的偵測規則")]
    public Task WhenSecurityAdminCreatesRuleNamed(string name) => PostRuleAsync(ValidRuleBody(name: name));

    [When(@"Security Admin 建立偵測規則，metric 為不支援的類型 ""(.*)""")]
    public Task WhenSecurityAdminCreatesRuleWithMetric(string metric)
        => PostRuleAsync(ValidRuleBody(metric: metric));

    [When(@"Security Admin 建立偵測規則，cooldown 為 (\d+)")]
    public Task WhenSecurityAdminCreatesRuleWithCooldown(int cooldown)
        => PostRuleAsync(ValidRuleBody(cooldown: $"PT{cooldown}S"));

    [When(@"Security Admin 更新 ""([^""]*)"" 的 threshold 為 (\d+)%")]
    public Task WhenSecurityAdminUpdatesThreshold(string alias, int threshold)
        => PutRuleAsync(alias, new { condition = ConditionBody("PT5M", threshold) });

    // 本場景只在乎失敗原因，payload 取合法值。
    [When(@"Security Admin 嘗試更新 ""([^""]*)""")]
    public Task WhenSecurityAdminTriesToUpdate(string alias) => PutRuleAsync(alias, new { cooldown = "PT10M" });

    [When(@"Security Admin 更新 ""([^""]*)""，未提供任何欄位")]
    public Task WhenSecurityAdminUpdatesNothing(string alias) => PutRuleAsync(alias, new { });

    [When(@"Security Admin 更新 ""([^""]*)"" 的 window 為 -(\d+)min")]
    public Task WhenSecurityAdminUpdatesWindowNegative(string alias, int minutes)
        => PutRuleAsync(alias, new { condition = ConditionBody($"-PT{minutes}M", 50) });

    [When(@"Security Admin 將 ""([^""]*)"" 設為(停用|啟用)")]
    public Task WhenSecurityAdminToggles(string alias, string state) => ToggleRuleAsync(alias, state == "啟用");

    [When(@"Security Admin 嘗試切換 ""([^""]*)""")]
    public Task WhenSecurityAdminTriesToToggle(string alias) => ToggleRuleAsync(alias, false);

    // -------------------------------------------------------------------------
    // Then
    // -------------------------------------------------------------------------

    [Then(@"規則建立成功，isActive 為 true")]
    public void ThenRuleIsCreated()
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.Created);

        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        var root = doc.RootElement;
        var ruleId = root.GetProperty("ruleId").GetGuid();
        root.GetProperty("name").GetString().Should().Be("high-failure-rate");
        root.GetProperty("isActive").GetBoolean().Should().BeTrue();
        root.GetProperty("action").GetString().Should().Be("Lock");
        root.GetProperty("cooldown").GetString().Should().Be("PT30M");
        root.GetProperty("createdAt").GetDateTimeOffset().Should().NotBe(default);
        var condition = root.GetProperty("condition");
        condition.GetProperty("metric").GetString().Should().Be("AUTH_FAILURE_RATE");
        condition.GetProperty("window").GetString().Should().Be("PT5M");
        condition.GetProperty("operator").GetString().Should().Be("GT");
        condition.GetProperty("threshold").GetProperty("type").GetString().Should().Be("static");
        condition.GetProperty("threshold").GetProperty("value").GetDouble().Should().Be(50);
        _ctx.Response.Headers.Location!.ToString().Should().EndWith($"/admin/detection-rules/{ruleId}");
    }

    [Then(@"""([^""]*)"" 的 threshold 更新為 (\d+)%")]
    public async Task ThenThresholdIsUpdated(string alias, int threshold)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK);

        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        var root = doc.RootElement;
        root.GetProperty("ruleId").GetGuid().Should().Be(_ruleIds[alias]);
        root.GetProperty("condition").GetProperty("threshold").GetProperty("value").GetDouble()
            .Should().Be(threshold);
        // 部分更新：未提供的欄位保持原值。
        root.GetProperty("action").GetString().Should().Be("Lock");
        root.GetProperty("cooldown").GetString().Should().Be("PT30M");

        var rule = await Db.DetectionRules.AsNoTracking().SingleAsync(r => r.Id == _ruleIds[alias]);
        rule.Condition.Threshold.Value.Should().Be(threshold);
    }

    [Then(@"""([^""]*)"" 的 isActive 變為 (true|false)")]
    public async Task ThenActivationIs(string alias, bool isActive)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK);

        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        var root = doc.RootElement;
        root.GetProperty("ruleId").GetGuid().Should().Be(_ruleIds[alias]);
        root.GetProperty("name").GetString().Should().Be(alias);
        root.GetProperty("isActive").GetBoolean().Should().Be(isActive);

        var rule = await Db.DetectionRules.AsNoTracking().SingleAsync(r => r.Id == _ruleIds[alias]);
        rule.IsActive.Should().Be(isActive);
    }

    private async Task ToggleRuleAsync(string alias, bool isActive)
    {
        _ctx.Response = await _ctx.Client.PostAsJsonAsync($"{RulesUrl}/{_ruleIds[alias]}/toggle", new { isActive });
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    private static object ConditionBody(string window, double threshold)
        => new
        {
            metric = "AUTH_FAILURE_RATE",
            window,
            @operator = "GT",
            threshold = new { type = "static", value = threshold },
        };

    private async Task SeedRuleAsync(string alias, double threshold = 50, bool isActive = true)
    {
        var rule = SeedRule(alias, threshold);
        rule.SetActive(isActive, DateTimeOffset.UtcNow);
        Db.DetectionRules.Add(rule);
        await Db.SaveChangesAsync();
        _ruleIds[alias] = rule.Id;
    }

    private async Task PutRuleAsync(string alias, object body)
    {
        _ctx.Response = await _ctx.Client.PutAsJsonAsync($"{RulesUrl}/{_ruleIds[alias]}", body);
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    private static object RuleBody(
        string name, string metric, string window, string @operator, double threshold, string action,
        string cooldown)
        => new
        {
            name,
            condition = new { metric, window, @operator, threshold = new { type = "static", value = threshold } },
            action,
            cooldown,
        };

    private static object ValidRuleBody(
        string name = "rule-1", string metric = "AUTH_FAILURE_RATE", string cooldown = "PT30M")
        => RuleBody(name, metric, "PT5M", "GT", 50, "Lock", cooldown);

    private static DetectionRule SeedRule(string name, double threshold = 50)
        => DetectionRule.Create(
            name,
            new RuleCondition(
                MetricType.AuthFailureRate, TimeSpan.FromMinutes(5), RuleOperator.Gt,
                new RuleThreshold(ThresholdType.Static, threshold)),
            RuleAction.Lock,
            TimeSpan.FromMinutes(30),
            DateTimeOffset.UtcNow);

    private async Task PostRuleAsync(object body)
    {
        _ctx.Response = await _ctx.Client.PostAsJsonAsync(RulesUrl, body);
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }
}
