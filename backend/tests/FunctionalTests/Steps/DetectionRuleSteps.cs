using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using FluentAssertions;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

[Binding]
public class DetectionRuleSteps(FunctionalTestContext ctx)
{
    private const string RulesUrl = "/api/v1/admin/detection-rules";

    private readonly FunctionalTestContext _ctx = ctx;

    // -------------------------------------------------------------------------
    // Given
    // -------------------------------------------------------------------------

    [Given(@"沒有名為 ""(.*)"" 的偵測規則")]
    public static void GivenNoRuleNamed(string name)
    {
        // no-op: rule is absent from DB by default
    }

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"Security Admin 建立偵測規則：name ""(.*)"", metric (\w+), window (\d+)min, operator (\w+), threshold (\d+)%, action (\w+), cooldown (\d+)min")]
    public Task WhenSecurityAdminCreatesRule(
        string name, string metric, int window, string @operator, int threshold, string action, int cooldown)
        => PostRuleAsync(RuleBody(
            name, metric, $"PT{window}M", @operator, threshold, action, $"PT{cooldown}M"));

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

    private async Task PostRuleAsync(object body)
    {
        _ctx.Response = await _ctx.Client.PostAsJsonAsync(RulesUrl, body);
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }
}
