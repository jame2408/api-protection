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
public class SecurityAlertSteps(FunctionalTestContext ctx)
{
    private const string TenantId = "tenant-A";

    private readonly FunctionalTestContext _ctx = ctx;
    private readonly Dictionary<string, Guid> _alertIds = [];
    private string _resolution = string.Empty;

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    private static DateTimeOffset FrozenNow => TestHooks.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();

    // -------------------------------------------------------------------------
    // Given
    // -------------------------------------------------------------------------

    [Given(@"SecurityAlert ""([^""]*)"" 狀態為 Open")]
    public Task GivenOpenAlert(string alias) => SeedAlertAsync(alias);

    [Given(@"SecurityAlert ""([^""]*)"" 狀態為 Acknowledged")]
    public Task GivenAcknowledgedAlert(string alias)
        => SeedAlertAsync(alias, alert => alert.Acknowledge("seed", FrozenNow));

    [Given(@"SecurityAlert ""([^""]*)"" 狀態為 Resolved")]
    public Task GivenResolvedAlert(string alias)
        => SeedAlertAsync(alias, alert => alert.Resolve("seed", "seed", FrozenNow));

    [Given(@"SecurityAlert ""([^""]*)"" 不存在")]
    public void GivenAlertDoesNotExist(string alias)
    {
        _alertIds[alias] = Guid.NewGuid();
    }

    private async Task SeedAlertAsync(string alias, Action<SecurityAlert>? arrange = null)
    {
        var alert = SecurityAlert.Raise(
            TenantId, Guid.NewGuid(), Guid.NewGuid(), Severity.High,
            new AlertDetails("AUTH_FAILURE_RATE", 50, 65, TimeSpan.FromMinutes(5)), FrozenNow);
        arrange?.Invoke(alert);
        Db.SecurityAlerts.Add(alert);
        await Db.SaveChangesAsync();
        _alertIds[alias] = alert.Id;
    }

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"Security Admin 確認 ""([^""]*)""")]
    public Task WhenSecurityAdminAcknowledges(string alias)
        => _ctx.PostNoBodyAndCaptureAsync(AlertUrl(alias, "acknowledge"));

    [When(@"Security Admin 解決 ""([^""]*)""，resolution 為「(.*)」")]
    public Task WhenSecurityAdminResolves(string alias, string resolution) => ResolveAsync(alias, resolution);

    [When(@"Security Admin 嘗試確認 ""([^""]*)""")]
    public Task WhenSecurityAdminTriesToAcknowledge(string alias) => WhenSecurityAdminAcknowledges(alias);

    // 本場景只在乎失敗原因，resolution 取合法值。
    [When(@"Security Admin 嘗試解決 ""([^""]*)""")]
    public Task WhenSecurityAdminTriesToResolve(string alias) => ResolveAsync(alias, "any");

    [When(@"Security Admin 解決 ""([^""]*)""，resolution 為空")]
    public Task WhenSecurityAdminResolvesWithoutResolution(string alias) => ResolveAsync(alias, string.Empty);

    // -------------------------------------------------------------------------
    // Then
    // -------------------------------------------------------------------------

    [Then(@"""([^""]*)"" 狀態變為 Acknowledged")]
    public async Task ThenAlertIsAcknowledged(string alias)
    {
        var alert = await RequireStatusAsync(alias, "Acknowledged");

        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        doc.RootElement.GetProperty("acknowledgedBy").GetString().Should().Be("security-admin-1");
        doc.RootElement.GetProperty("acknowledgedAt").GetDateTimeOffset().Should().Be(FrozenNow);
        alert.AcknowledgedBy.Should().Be("security-admin-1");
        alert.AcknowledgedAt.Should().Be(FrozenNow);
    }

    [Then(@"""([^""]*)"" 狀態變為 Resolved")]
    public async Task ThenAlertIsResolved(string alias)
    {
        var alert = await RequireStatusAsync(alias, "Resolved");

        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        doc.RootElement.GetProperty("resolvedBy").GetString().Should().Be("security-admin-1");
        doc.RootElement.GetProperty("resolution").GetString().Should().Be(_resolution);
        doc.RootElement.GetProperty("resolvedAt").GetDateTimeOffset().Should().Be(FrozenNow);
        alert.ResolvedBy.Should().Be("security-admin-1");
        alert.Resolution.Should().Be(_resolution);
        alert.ResolvedAt.Should().Be(FrozenNow);
    }

    [Then(@"確認失敗，錯誤原因為「只有 Open 狀態的 Alert 可以確認」")]
    public void ThenAcknowledgeFails()
        => ProblemAssertions.RequireProblem(
            _ctx.Response!, _ctx.ResponseBody!, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");

    [Then(@"解決失敗，錯誤原因為「必須提供解決說明」")]
    public void ThenResolveFails()
        => ProblemAssertions.RequireProblem(
            _ctx.Response!, _ctx.ResponseBody!, HttpStatusCode.BadRequest, "VALIDATION_ERROR:resolution_required");

    private async Task ResolveAsync(string alias, string resolution)
    {
        _resolution = resolution;
        _ctx.Response = await _ctx.Client.PostAsJsonAsync(AlertUrl(alias, "resolve"), new { resolution });
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    private async Task<SecurityAlert> RequireStatusAsync(string alias, string status)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK);

        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        doc.RootElement.GetProperty("alertId").GetGuid().Should().Be(_alertIds[alias]);
        doc.RootElement.GetProperty("status").GetString().Should().Be(status);

        var alert = await Db.SecurityAlerts.AsNoTracking().SingleAsync(a => a.Id == _alertIds[alias]);
        alert.Status.ToString().Should().Be(status);
        return alert;
    }

    private string AlertUrl(string alias, string action)
        => $"/api/v1/tenants/{TenantId}/alerts/{_alertIds[alias]}/{action}";
}
