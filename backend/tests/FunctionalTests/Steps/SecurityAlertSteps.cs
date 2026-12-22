using System.Net;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using FluentAssertions;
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

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    private static DateTimeOffset FrozenNow => TestHooks.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();

    // -------------------------------------------------------------------------
    // Given
    // -------------------------------------------------------------------------

    [Given(@"SecurityAlert ""([^""]*)"" 狀態為 Open")]
    public async Task GivenOpenAlert(string alias)
    {
        var alert = SecurityAlert.Raise(
            TenantId, Guid.NewGuid(), Guid.NewGuid(), Severity.High,
            new AlertDetails("AUTH_FAILURE_RATE", 50, 65, TimeSpan.FromMinutes(5)), FrozenNow);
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
