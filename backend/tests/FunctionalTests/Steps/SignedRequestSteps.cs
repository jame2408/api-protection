using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.FunctionalTests.Signatures;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

/// <summary>29_ValidateSignedRequest.feature: the test plays the client and the gateway.</summary>
[Binding]
public class SignedRequestSteps(FunctionalTestContext ctx, SignatureState state)
{
    private static readonly byte[] Content = "{\"amount\":100}"u8.ToArray();

    private readonly FunctionalTestContext _ctx = ctx;
    private readonly SignatureState _state = state;
    private GatewayReport? _sent;
    private Guid _signedKeyId;

    /// <summary>What the gateway forwards; defaults match what the client signed.</summary>
    private sealed record GatewayReport(
        string Method, string Authority, string Path, string Query, string ContentType, string ContentDigest,
        string BodySha256, string SignatureInput, string Signature);

    private AppDbContext Db => _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    private long Now => _ctx.ServiceScope!.ServiceProvider.GetRequiredService<TimeProvider>()
        .GetUtcNow().ToUnixTimeSeconds();

    private GatewayReport Sign(Guid keyId, TestSigner signer, long createdOffset = 0)
    {
        _signedKeyId = keyId;
        var digest = TestSigner.ContentDigest(Content);
        var signed = signer.Sign(
            [
                ("@method", "POST"), ("@authority", "api.example.com"), ("@path", "/orders"), ("@query", "?a=1"),
                ("content-type", "application/json"), ("content-digest", digest),
            ],
            TestSigner.Parameters(keyId, Now + createdOffset, TestSigner.NewNonce()));

        return new GatewayReport(
            "POST", "api.example.com", "/orders", "?a=1", "application/json", digest,
            Convert.ToBase64String(SHA256.HashData(Content)), signed.SignatureInput, signed.Signature);
    }

    private GatewayReport SignAs(string alias, long createdOffset = 0)
        => Sign(_ctx.SeededKeys[alias], _state.SignerFor(alias), createdOffset);

    // 沒指定 Gateway 環境時，視為與簽署的金鑰同一環境；不存在的 keyid 用 Production。
    private async Task SendAsync(
        GatewayReport report, string requestedScope = "orders:write", string? environment = null)
    {
        environment ??= await Db.ApiKeys.AsNoTracking()
            .Where(k => k.Id == _signedKeyId).Select(k => k.Environment).SingleOrDefaultAsync() ?? "Production";
        _ctx.AuthenticateAs(TestTokenFactory.CreateKeyValidatorToken());
        _sent = report;
        _ctx.Response = await _ctx.Client.PostAsJsonAsync(
            "/api/internal/v1/validate-key",
            new { signature = report, sourceIp = "203.0.113.42", requestedScope, environment });
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    private void RequireValid()
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
        using var body = JsonDocument.Parse(_ctx.ResponseBody!);
        body.RootElement.GetProperty("valid").GetBoolean().Should().BeTrue(_ctx.ResponseBody);
    }

    [Given(@"Gateway 轉送過 ""([^""]*)"" 簽署的請求")]
    public async Task GivenAlreadyForwarded(string alias)
    {
        await SendAsync(SignAs(alias));
        RequireValid();
    }

    [Given(@"簽章金鑰 ""([^""]*)"" 已撤銷")]
    public async Task GivenRevoked(string alias)
    {
        var key = await Db.ApiKeys.SingleAsync(k => k.Id == _ctx.SeededKeys[alias]);
        Db.Entry(key).Property(k => k.Status).CurrentValue = ApiKeyStatus.Revoked;
        await Db.SaveChangesAsync();
    }

    [Given(@"簽章金鑰 ""([^""]*)"" 輪替中")]
    public async Task GivenRotating(string alias)
    {
        var key = await Db.ApiKeys.SingleAsync(k => k.Id == _ctx.SeededKeys[alias]);
        key.InitiateRotation(Guid.NewGuid(), TimeSpan.FromHours(1), DateTimeOffset.UtcNow);
        key.ClearDomainEvents();
        await Db.SaveChangesAsync();
    }

    [When(@"Gateway 轉送 ""([^""]*)"" 簽署的請求")]
    public Task WhenForwarding(string alias) => SendAsync(SignAs(alias));

    [When(@"(Sandbox|Production) 環境的 Gateway 轉送 ""([^""]*)"" 簽署的請求")]
    public Task WhenForwardingFrom(string environment, string alias)
        => SendAsync(SignAs(alias), environment: environment);

    [When(@"Gateway 轉送 ""([^""]*)"" 簽署的請求，requestedScope ""([^""]*)""")]
    public Task WhenForwardingForScope(string alias, string scope) => SendAsync(SignAs(alias), scope);

    [When(@"Gateway 轉送 ""([^""]*)"" 簽署的請求，但(方法|主機|路徑|query|內容類型|內容)被改過")]
    public Task WhenForwardingTampered(string alias, string field)
    {
        var report = SignAs(alias);

        return SendAsync(field switch
        {
            "方法" => report with { Method = "PUT" },
            "主機" => report with { Authority = "admin.example.com" },
            "路徑" => report with { Path = "/refunds" },
            "query" => report with { Query = "?a=2" },
            "內容類型" => report with { ContentType = "text/plain" },
            // Gateway 依實際收到的內容算雜湊；header 仍是使用方簽的那一個。
            _ => report with { BodySha256 = Convert.ToBase64String(SHA256.HashData("{\"amount\":999}"u8)) },
        });
    }

    [When(@"Gateway 轉送 ""([^""]*)"" 在現在 ([+-]\d+) 秒簽署的請求")]
    public Task WhenForwardingAt(string alias, int offset) => SendAsync(SignAs(alias, offset));

    [When(@"Gateway 原樣再送一次")]
    public Task WhenReplaying() => SendAsync(_sent!);

    [When(@"Gateway 轉送以不存在的 keyid 簽署的請求")]
    public Task WhenForwardingUnknownKey() => SendAsync(Sign(Guid.NewGuid(), _state.SignerFor("stranger")));

    [When(@"Gateway 轉送 keyid 指向 ""([^""]*)"" 的簽章請求")]
    public Task WhenForwardingForBearerKey(string alias)
        => SendAsync(Sign(_ctx.SeededKeys[alias], _state.SignerFor("stranger")));

    [When(@"Gateway 轉送 (\d+) 個冒用 ""([^""]*)"" 的無效簽章")]
    public async Task WhenForwardingForgeries(int count, string alias)
    {
        for (var i = 0; i < count; i++)
        {
            await SendAsync(Sign(_ctx.SeededKeys[alias], _state.SignerFor("attacker")));
            _ctx.ResponseBody.Should().Contain("SIGNATURE_INVALID");
        }

        await TestHooks.Factory.Services.FlushTelemetryAsync();
    }

    [Then(@"回應的 cacheable 為 false")]
    public void ThenNotCacheable()
    {
        using var body = JsonDocument.Parse(_ctx.ResponseBody!);
        body.RootElement.GetProperty("cacheable").GetBoolean().Should().BeFalse();
    }

    [Then(@"Gateway 轉送 ""([^""]*)"" 簽署的請求仍通過驗證")]
    public async Task ThenStillValid(string alias)
    {
        await SendAsync(SignAs(alias));
        RequireValid();
    }
}
