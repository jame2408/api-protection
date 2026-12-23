using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.CreateApiKey;
using ApiKeyManagement.KeyLifecycle.RotateKey;
using ApiKeyManagement.TeamAccess.Domain;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

/// <summary>26_GrantedKeys.feature.</summary>
[Binding]
public class GrantedKeySteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    private string TenantUrl => $"/api/v1/tenants/{_ctx.CurrentTenantId}";

    private Task<Team> TeamNamedAsync(string name)
        => Db.Teams.AsNoTracking().SingleAsync(t => t.Name == name && t.TenantId == _ctx.CurrentTenantId);

    private async Task CaptureAsync(Task<HttpResponseMessage> request)
    {
        _ctx.Response = await request;
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    private async Task CreateKeyAsync(string team, string keyAlias, string scope, Guid? grantId)
    {
        var consumerId = (await TeamNamedAsync(team)).ConsumerId;
        await CaptureAsync(_ctx.Client.PostAsJsonAsync(
            $"{TenantUrl}/consumers/{consumerId}/keys",
            new CreateApiKeyEndpoint.Request(
                keyAlias, "Production", [scope], DateTimeOffset.UtcNow.AddDays(30), grantId)));

        if (_ctx.Response!.IsSuccessStatusCode)
        {
            using var body = JsonDocument.Parse(_ctx.ResponseBody!);
            _ctx.SeededKeys[keyAlias] = body.RootElement.GetProperty("keyId").GetGuid();
            _ctx.SeededRawKeys[keyAlias] = body.RootElement.GetProperty("rawKey").GetString()!;
        }
    }

    private async Task<Guid?> GrantOfAsync(Guid keyId)
    {
        var response = await _ctx.Client.GetAsync($"{TenantUrl}/keys/{keyId}");
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, text);
        using var body = JsonDocument.Parse(text);
        var grantId = body.RootElement.GetProperty("grantId");

        return grantId.ValueKind == JsonValueKind.Null ? null : grantId.GetGuid();
    }

    [When(@"""([^""]*)"" 以該授權建立金鑰 ""([^""]*)""，scope 為 ""([^""]*)""")]
    public Task WhenCreatingUnderGrant(string team, string keyAlias, string scope)
        => CreateKeyAsync(team, keyAlias, scope, _ctx.CurrentGrantId);

    [When(@"""([^""]*)"" 建立金鑰 ""([^""]*)""，scope 為 ""([^""]*)""，不帶授權")]
    public Task WhenCreatingWithoutGrant(string team, string keyAlias, string scope)
        => CreateKeyAsync(team, keyAlias, scope, null);

    [Given(@"""([^""]*)"" 已以該授權持有金鑰 ""([^""]*)""，scope 為 ""([^""]*)""")]
    public async Task GivenKeyUnderGrant(string team, string keyAlias, string scope)
    {
        await CreateKeyAsync(team, keyAlias, scope, _ctx.CurrentGrantId);
        ThenKeyCreated();
    }

    [Given(@"""([^""]*)"" 持有無授權的金鑰 ""([^""]*)""，scope 為 ""([^""]*)""")]
    public async Task GivenKeyWithoutGrant(string team, string keyAlias, string scope)
    {
        _ctx.AddSeedKey(keyAlias, consumerId: (await TeamNamedAsync(team)).ConsumerId, scopes: [scope]);
        await Db.SaveChangesAsync();
    }

    [When(@"操作者輪替 ""([^""]*)""")]
    public Task WhenRotating(string keyAlias)
        => CaptureAsync(_ctx.Client.PostAsJsonAsync(
            $"{TenantUrl}/keys/{_ctx.SeededKeys[keyAlias]}/rotate", new RotateKeyEndpoint.Request(null)));

    [Then(@"輪替成功")]
    public void ThenRotated()
        => _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);

    [Then(@"後繼金鑰的 grantId 為該授權")]
    public async Task ThenSuccessorCarriesGrant()
    {
        using var body = JsonDocument.Parse(_ctx.ResponseBody!);
        var successor = body.RootElement.GetProperty("newKey").GetProperty("keyId").GetGuid();

        (await GrantOfAsync(successor)).Should().Be(_ctx.CurrentGrantId);
    }

    [Then(@"金鑰建立成功")]
    public void ThenKeyCreated()
        => _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.Created, _ctx.ResponseBody);

    [Then(@"金鑰 ""([^""]*)"" 的詳情 grantId 為該授權")]
    public async Task ThenKeyCarriesGrant(string keyAlias)
        => (await GrantOfAsync(_ctx.SeededKeys[keyAlias])).Should().Be(_ctx.CurrentGrantId);
}
