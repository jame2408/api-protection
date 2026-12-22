using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

[Binding]
public class DetectionRuleSteps(FunctionalTestContext ctx)
{
    private const string RulesUrl = "/api/v1/admin/detection-rules";

    private readonly FunctionalTestContext _ctx = ctx;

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

    private static DetectionRule SeedRule(string name)
        => DetectionRule.Create(
            name,
            new RuleCondition(
                MetricType.AuthFailureRate, TimeSpan.FromMinutes(5), RuleOperator.Gt,
                new RuleThreshold(ThresholdType.Static, 50)),
            RuleAction.Lock,
            TimeSpan.FromMinutes(30),
            DateTimeOffset.UtcNow);

    private async Task PostRuleAsync(object body)
    {
        _ctx.Response = await _ctx.Client.PostAsJsonAsync(RulesUrl, body);
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }
}
