using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TenantManagement.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

[Binding]
public class TenantManagementSteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;

    private string _requestedName = string.Empty;
    private string? _requestedReason;
    private string _requestedDescription = string.Empty;
    private ConsumerValidationResult? _validation;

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

    [Given(@"租戶 ""(.*)"" status 為 (Active|Suspended)")]
    public async Task GivenTenantStatus(string tenantId, TenantStatus status)
    {
        _ctx.CurrentTenantId = tenantId;
        _ctx.AddSeedTenant(tenantId, status);
        await Db.SaveChangesAsync();
    }

    [Given(@"""([^""]*)"" 內沒有名為 ""([^""]*)"" 的 Consumer")]
    public static void GivenNoConsumerNamed(string tenantId, string name)
    {
        // no-op: consumer is absent from DB by default
    }

    [Given(@"租戶 ""([^""]*)"" 內已有名為 ""([^""]*)"" 的 Consumer")]
    public async Task GivenConsumerNamed(string tenantId, string name)
    {
        _ctx.AddSeedTenant(tenantId);
        _ctx.AddSeedConsumer(name, tenantId);
        await Db.SaveChangesAsync();
    }

    [Given(@"Consumer ""([^""]*)"" 存在且屬於 ""([^""]*)""")]
    public async Task GivenConsumerExists(string consumerId, string tenantId)
    {
        _ctx.CurrentTenantId = tenantId;
        _ctx.AddSeedTenant(tenantId);
        _ctx.AddSeedConsumer(consumerId, tenantId);
        await Db.SaveChangesAsync();
    }

    [Given(@"Consumer ""([^""]*)"" 不存在")]
    public void GivenConsumerDoesNotExist(string consumerId)
    {
        _ctx.CurrentTenantId = "tenant-A";
        // no-op: consumer is absent from DB by default
    }

    [Given(@"""([^""]*)"" 內已有 Consumer ""([^""]*)"" 和 ""([^""]*)""")]
    public async Task GivenTwoConsumers(string tenantId, string first, string second)
    {
        _ctx.CurrentTenantId = tenantId;
        _ctx.AddSeedTenant(tenantId);
        _ctx.AddSeedConsumer(first, tenantId);
        _ctx.AddSeedConsumer(second, tenantId);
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

    [When(@"Platform Admin 暫停 ""([^""]*)""，reason 為「(.*)」")]
    public Task WhenPlatformAdminSuspends(string tenantId, string reason)
    {
        _requestedReason = reason;
        return PostTenantActionAsync(tenantId, "suspend", new { reason });
    }

    // 本場景只在乎失敗原因，reason 取合法值。
    [When(@"Platform Admin 暫停 ""([^""]*)""")]
    public Task WhenPlatformAdminSuspends(string tenantId)
        => WhenPlatformAdminSuspends(tenantId, "違反使用條款");

    [When(@"Platform Admin 重新啟用 ""([^""]*)""")]
    public Task WhenPlatformAdminReactivates(string tenantId)
        => PostTenantActionAsync(tenantId, "reactivate");

    [When(@"Platform Admin 嘗試暫停 ""([^""]*)""")]
    public Task WhenPlatformAdminTriesToSuspend(string tenantId)
        => WhenPlatformAdminSuspends(tenantId);

    [When(@"Tenant Admin 在 ""([^""]*)"" 註冊 Consumer，name ""([^""]*)"", description ""([^""]*)""")]
    public Task WhenTenantAdminRegistersConsumer(string tenantId, string name, string description)
        => PostConsumerAsync(tenantId, name, description);

    [When(@"Tenant Admin 在 ""([^""]*)"" 註冊名為 ""([^""]*)"" 的 Consumer")]
    public Task WhenTenantAdminRegistersConsumerNamed(string tenantId, string name)
        => PostConsumerAsync(tenantId, name, "any");

    // 本場景只在乎失敗原因，payload 取合法值。
    [When(@"Tenant Admin 嘗試在 ""([^""]*)"" 註冊 Consumer")]
    public Task WhenTenantAdminTriesToRegisterConsumer(string tenantId)
        => PostConsumerAsync(tenantId, "any-consumer", "any");

    // full replacement（api-spec.md §3.1.8）：未改的 name 沿用 seed 值（等於 id）。
    [When(@"Tenant Admin 更新 ""([^""]*)"" 的 description 為「(.*)」")]
    public Task WhenTenantAdminUpdatesDescription(string consumerId, string description)
        => PutConsumerAsync(_ctx.CurrentTenantId, consumerId, consumerId, description);

    // 本場景只在乎失敗原因，payload 取合法值。
    [When(@"Tenant Admin 嘗試更新 ""([^""]*)""")]
    public Task WhenTenantAdminTriesToUpdateConsumer(string consumerId)
        => PutConsumerAsync(_ctx.CurrentTenantId, consumerId, "any-consumer", "any");

    // 以自己的租戶路徑操作他人的 consumer。
    [When(@"Tenant Admin 以 ""([^""]*)"" 身份嘗試更新 ""([^""]*)""")]
    public Task WhenOtherTenantAdminTriesToUpdate(string tenantId, string consumerId)
        => PutConsumerAsync(tenantId, consumerId, "any-consumer", "any");

    [When(@"Tenant Admin 將 ""([^""]*)"" 的 name 更新為 ""([^""]*)""")]
    public Task WhenTenantAdminRenames(string consumerId, string name)
        => PutConsumerAsync(_ctx.CurrentTenantId, consumerId, name, "any");

    // I1 沒有對外端點：直接呼叫跨 BC contract。
    [When(@"Key Lifecycle 查詢 ValidateConsumer\(tenantId: ""([^""]*)"", consumerId: ""([^""]*)""\)")]
    public async Task WhenKeyLifecycleValidatesConsumer(string tenantId, string consumerId)
        => _validation = await _ctx.InScopedHandlerAsync<IConsumerValidator, ConsumerValidationResult>(
            validator => validator.ValidateAsync(tenantId, consumerId));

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

    [Then(@"""([^""]*)"" 的 status 變為 (Active|Suspended)")]
    public async Task ThenTenantStatusBecomes(string tenantId, TenantStatus status)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK);

        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        doc.RootElement.GetProperty("tenantId").GetString().Should().Be(tenantId);
        doc.RootElement.GetProperty("name").GetString().Should().Be(tenantId);
        doc.RootElement.GetProperty("status").GetString().Should().Be(status.ToString());

        var tenant = await Db.Tenants.AsNoTracking().SingleAsync(t => t.Id == tenantId);
        tenant.Status.Should().Be(status);
        tenant.SuspensionReason.Should().Be(status == TenantStatus.Suspended ? _requestedReason : null);
    }

    [Then(@"操作失敗，錯誤原因為「(.*)」")]
    public void ThenTenantOperationFails(string reason)
    {
        // api-spec.md §3.1 錯誤碼 wire contract — 刻意重述字面值。
        var map = new Dictionary<string, (HttpStatusCode Status, string ErrorCode)>
        {
            ["租戶狀態非 Suspended"] = (HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION"),
            ["租戶不存在"] = (HttpStatusCode.NotFound, "NOT_FOUND"),
            ["規則不存在"] = (HttpStatusCode.NotFound, "NOT_FOUND"),
            ["Alert 不存在"] = (HttpStatusCode.NotFound, "NOT_FOUND"),
            ["Alert 已解決，無法再操作"] = (HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION"),
        };
        var (status, errorCode) = map[reason];

        ProblemAssertions.RequireProblem(_ctx.Response!, _ctx.ResponseBody!, status, errorCode);
    }

    [Then(@"Consumer 建立成功，歸屬 ""([^""]*)""")]
    public async Task ThenConsumerIsRegistered(string tenantId)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.Created);

        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        var root = doc.RootElement;
        var consumerId = root.GetProperty("consumerId").GetString()!;
        root.GetProperty("tenantId").GetString().Should().Be(tenantId);
        root.GetProperty("name").GetString().Should().Be(_requestedName);
        root.GetProperty("description").GetString().Should().Be(_requestedDescription);
        root.GetProperty("createdAt").GetDateTimeOffset().Should().Be(FrozenNow);
        _ctx.Response.Headers.Location!.ToString()
            .Should().EndWith($"/tenants/{tenantId}/consumers/{consumerId}");

        var consumer = await Db.Consumers.AsNoTracking().SingleAsync(c => c.Id == consumerId);
        consumer.TenantId.Should().Be(tenantId);
        consumer.Name.Should().Be(_requestedName);
        consumer.Description.Should().Be(_requestedDescription);
        consumer.CreatedAt.Should().Be(FrozenNow);
    }

    [Then(@"註冊失敗，錯誤原因為「(.*)」")]
    public void ThenRegistrationFails(string reason)
    {
        // api-spec.md §3.1.5 錯誤碼 wire contract — 刻意重述字面值。
        var map = new Dictionary<string, (HttpStatusCode Status, string ErrorCode)>
        {
            ["租戶已暫停，無法新增 Consumer"] = (HttpStatusCode.Forbidden, "TENANT_SUSPENDED"),
            ["Consumer 名稱在此租戶內已存在"] = (HttpStatusCode.Conflict, "CONSUMER_NAME_DUPLICATE"),
        };
        var (status, errorCode) = map[reason];

        ProblemAssertions.RequireProblem(_ctx.Response!, _ctx.ResponseBody!, status, errorCode);
    }

    [Then(@"""([^""]*)"" 的 description 更新為「(.*)」")]
    public async Task ThenDescriptionIsUpdated(string consumerId, string description)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK);

        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        var root = doc.RootElement;
        root.GetProperty("consumerId").GetString().Should().Be(consumerId);
        root.GetProperty("tenantId").GetString().Should().Be(_ctx.CurrentTenantId);
        root.GetProperty("name").GetString().Should().Be(consumerId);
        root.GetProperty("description").GetString().Should().Be(description);

        var consumer = await Db.Consumers.AsNoTracking().SingleAsync(c => c.Id == consumerId);
        consumer.Description.Should().Be(description);
        root.GetProperty("createdAt").GetDateTimeOffset()
            .Should().BeCloseTo(consumer.CreatedAt, TimeSpan.FromMilliseconds(1));
    }

    private async Task PutConsumerAsync(string tenantId, string consumerId, string name, string description)
    {
        AuthenticateAsTenantAdmin(tenantId);
        _ctx.Response = await _ctx.Client.PutAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/consumers/{consumerId}", new { name, description });
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    private async Task PostConsumerAsync(string tenantId, string name, string description)
    {
        _requestedName = name;
        _requestedDescription = description;
        AuthenticateAsTenantAdmin(tenantId);
        _ctx.Response = await _ctx.Client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/consumers", new { name, description });
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    private void AuthenticateAsTenantAdmin(string tenantId)
        => _ctx.AuthenticateAs(TestTokenFactory.CreateTenantAdminToken(tenantId: tenantId));

    [Then(@"回傳 valid = true, tenantStatus = Active")]
    public void ThenConsumerIsValid()
    {
        _validation!.IsValid.Should().BeTrue();
        _validation.ErrorCode.Should().BeNull();
        _validation.TenantStatus.Should().Be("Active");
    }

    [Then(@"回傳錯誤 (\w+)")]
    public void ThenValidationFails(string errorCode)
    {
        _validation!.IsValid.Should().BeFalse();
        _validation.ErrorCode.Should().Be(errorCode);
    }

    private async Task PostTenantActionAsync(string tenantId, string action, object? body = null)
    {
        _ctx.AuthenticateAs(TestTokenFactory.CreatePlatformAdminToken());
        var url = $"/api/v1/admin/tenants/{tenantId}/{action}";
        if (body is null)
        {
            await _ctx.PostNoBodyAndCaptureAsync(url);
            return;
        }

        _ctx.Response = await _ctx.Client.PostAsJsonAsync(url, body);
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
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
