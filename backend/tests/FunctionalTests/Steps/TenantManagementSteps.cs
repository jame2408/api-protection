using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TestInfrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

[Binding]
public class TenantManagementSteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;

    private string _requestedName = string.Empty;

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    // -------------------------------------------------------------------------
    // Given
    // -------------------------------------------------------------------------

    [Given(@"沒有名為 ""(.*)"" 的租戶")]
    public static void GivenNoTenantNamed(string name)
    {
        // no-op: tenant is absent from DB by default
    }

    [Given(@"已存在名為 ""(.*)"" 的租戶")]
    public async Task GivenTenantNamed(string name)
    {
        _ctx.AddSeedTenant(name);
        await Db.SaveChangesAsync();
    }

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"Platform Admin 建立租戶，name 為 ""(.*)""")]
    public Task WhenPlatformAdminCreatesTenant(string name) => PostTenantAsync(name);

    [When(@"Platform Admin 建立名為 ""(.*)"" 的租戶")]
    public Task WhenPlatformAdminCreatesTenantNamed(string name) => PostTenantAsync(name);

    [When(@"Platform Admin 建立租戶，name 為空")]
    public Task WhenPlatformAdminCreatesUnnamedTenant() => PostTenantAsync(string.Empty);

    // -------------------------------------------------------------------------
    // Then
    // -------------------------------------------------------------------------

    [Then(@"租戶建立成功，status 為 Active")]
    public async Task ThenTenantIsCreated()
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.Created);

        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        var root = doc.RootElement;
        var tenantId = root.GetProperty("tenantId").GetString()!;
        root.GetProperty("name").GetString().Should().Be(_requestedName);
        root.GetProperty("status").GetString().Should().Be("Active");
        root.GetProperty("createdAt").GetDateTimeOffset().Should().Be(FrozenNow);
        _ctx.Response.Headers.Location!.ToString().Should().EndWith($"/admin/tenants/{tenantId}");

        var tenant = await Db.Tenants.AsNoTracking().SingleAsync(t => t.Id == tenantId);
        tenant.Name.Should().Be(_requestedName);
        tenant.CreatedAt.Should().Be(FrozenNow);
    }

    private DateTimeOffset FrozenNow =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();

    private async Task PostTenantAsync(string name)
    {
        _requestedName = name;
        _ctx.AuthenticateAs(TestTokenFactory.CreatePlatformAdminToken());
        _ctx.Response = await _ctx.Client.PostAsJsonAsync("/api/v1/admin/tenants", new { name });
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }
}
