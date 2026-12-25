using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.FunctionalTests.Signatures;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

/// <summary>28_SignatureKeys.feature.</summary>
[Binding]
public class SignatureKeySteps(FunctionalTestContext ctx, SignatureState state)
{
    private const string Consumer = "consumer-1";

    private readonly FunctionalTestContext _ctx = ctx;
    private readonly SignatureState _state = state;
    private string? _sentPublicKey;

    private AppDbContext Db => _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    private JsonElement Body
    {
        get
        {
            using var body = JsonDocument.Parse(_ctx.ResponseBody!);
            return body.RootElement.Clone();
        }
    }

    private Task<ApiKey> KeyAsync(string alias)
        => Db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == _ctx.SeededKeys[alias]);

    private async Task CaptureAsync(Task<HttpResponseMessage> request)
    {
        _ctx.Response = await request;
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    private void AuthenticateAsConsumer()
        => _ctx.AuthenticateAs(TestTokenFactory.CreateConsumerToken(
            sub: "developer", tenantId: _ctx.CurrentTenantId, consumerId: Consumer));

    private async Task CreateAsync(string name, string scope, string? credentialType, string? publicKey)
    {
        AuthenticateAsConsumer();
        _sentPublicKey = publicKey;
        await CaptureAsync(_ctx.Client.PostAsJsonAsync(
            $"/api/v1/tenants/{_ctx.CurrentTenantId}/consumers/{Consumer}/keys",
            new
            {
                name,
                environment = "Production",
                scopes = new[] { scope },
                expiresAt = DateTimeOffset.UtcNow.AddDays(30),
                credentialType,
                publicKey,
            }));
    }

    private async Task RotateAsync(string alias, string? publicKey)
    {
        AuthenticateAsConsumer();
        await CaptureAsync(_ctx.Client.PostAsJsonAsync(
            $"/api/v1/tenants/{_ctx.CurrentTenantId}/keys/{_ctx.SeededKeys[alias]}/rotate",
            new { publicKey }));
    }

    [Given(@"租戶 ""([^""]*)"" 有 Consumer ""([^""]*)"" 可建立金鑰")]
    public async Task GivenTenantWithConsumer(string tenantId, string consumerId)
    {
        _ctx.CurrentTenantId = tenantId;
        _ctx.AddSeedTenant(tenantId);
        _ctx.AddSeedConsumer(consumerId, tenantId);
        await Db.SaveChangesAsync();
    }

    [Given(@"scope ""([^""]*)"" (不需要|需要)簽章")]
    public async Task GivenScope(string scope, string requirement)
    {
        var entry = await Db.ScopeRegistryEntries.FindAsync(scope);
        if (entry is null)
            Db.ScopeRegistryEntries.Add(entry = new ScopeRegistryEntry(scope));
        entry.RequiresSignature = requirement == "需要";
        await Db.SaveChangesAsync();
    }

    [Given(@"Bearer 金鑰 ""([^""]*)"" 的 scope 為 ""([^""]*)""")]
    public async Task GivenBearerKey(string alias, string scope)
    {
        _ctx.AddSeedKey(alias, consumerId: Consumer, scopes: [scope]);
        await Db.SaveChangesAsync();
    }

    [Given(@"簽章金鑰 ""([^""]*)"" 的 scope 為 ""([^""]*)""")]
    public async Task GivenSignatureKey(string alias, string scope)
    {
        // 驗證場景沒有先建租戶：金鑰本身就是全部前提。
        if (string.IsNullOrEmpty(_ctx.CurrentTenantId))
            _ctx.CurrentTenantId = "tenant-A";
        _ctx.AddSeedSignatureKey(alias, _state.SignerFor(alias), scope, Consumer);
        await Db.SaveChangesAsync();
    }

    [Given(@"scope ""([^""]*)"" 待核可")]
    public async Task GivenPendingScope(string scope)
    {
        var team = _ctx.AddSeedTeam("team-A", "team-consumer", "alice");
        Db.ScopeRegistryEntries.Add(new ScopeRegistryEntry(scope)
        {
            OwnerTeamId = team.Id,
            Status = ScopeStatus.Pending,
        });
        await Db.SaveChangesAsync();
    }

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"""consumer-1"" 以新公鑰建立金鑰 ""([^""]*)""，scope 為 ""([^""]*)""")]
    public async Task WhenCreatingSignatureKey(string alias, string scope)
        => await CreateAsync(alias, scope, credentialType: null, _state.SignerFor(alias).PublicKeyPem);

    [When(@"""consumer-1"" 指定 Bearer 建立金鑰，scope 為 ""([^""]*)""")]
    public Task WhenCreatingBearerKey(string scope) => CreateAsync("bearer", scope, "Bearer", publicKey: null);

    [When(@"""consumer-1"" 以(.*)建立簽章金鑰")]
    public Task WhenCreatingWithBadPublicKey(string kind)
    {
        using var signer = new TestSigner();
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var publicKey = kind switch
        {
            "空值" => null,
            "私鑰" => signer.PrivateKeyPem,
            "P-384 公鑰" => p384.ExportSubjectPublicKeyInfoPem(),
            "壓縮點公鑰" => signer.CompressedPublicKeyPem,
            _ => "-----BEGIN PUBLIC KEY----- not base64",
        };

        return CreateAsync("bad", "pii:read", "Signature", publicKey);
    }

    [When(@"""consumer-1"" 以 ""([^""]*)"" 的公鑰建立另一把金鑰")]
    public Task WhenReusingPublicKey(string alias)
        => CreateAsync("another", "pii:read", "Signature", _state.SignerFor(alias).PublicKeyPem);

    [When(@"操作者以新公鑰輪替 ""([^""]*)""")]
    public Task WhenRotatingWithNewKey(string alias) => RotateAsync(alias, _state.SignerFor("rotated").PublicKeyPem);

    [When(@"操作者輪替 ""([^""]*)""，公鑰為(未附|原公鑰)")]
    public Task WhenRotatingWithoutNewKey(string alias, string kind)
        => RotateAsync(alias, kind == "原公鑰" ? _state.SignerFor(alias).PublicKeyPem : null);

    [When(@"操作者核可 scope ""([^""]*)""，簽章要求為(未指定|不需要)")]
    public Task WhenApproving(string scope, string requirement)
        => CaptureAsync(requirement == "未指定"
            ? _ctx.Client.PostAsync($"/api/v1/admin/scopes/{scope}/approve", null)
            : _ctx.Client.PostAsJsonAsync(
                $"/api/v1/admin/scopes/{scope}/approve", new { requiresSignature = false }));

    [When(@"操作者要求 scope ""([^""]*)"" 需要簽章")]
    public Task WhenRequiringSignature(string scope) => PutRequirementAsync(scope, force: false);

    [When(@"操作者確認要求 scope ""([^""]*)"" 需要簽章")]
    public Task WhenForcingSignature(string scope) => PutRequirementAsync(scope, force: true);

    private Task PutRequirementAsync(string scope, bool force)
        => CaptureAsync(_ctx.Client.PutAsJsonAsync(
            $"/api/v1/admin/scopes/{scope}/signature-requirement", new { required = true, force }));

    // -------------------------------------------------------------------------
    // Then
    // -------------------------------------------------------------------------

    [Then(@"回應為簽章金鑰，含 thumbprint 與演算法，不含 rawKey")]
    public void ThenSignatureKeyResponse()
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.Created, _ctx.ResponseBody);
        var body = Body;
        _ctx.SeededKeys["key-S"] = body.GetProperty("keyId").GetGuid();

        body.GetProperty("credentialType").GetString().Should().Be("Signature");
        body.GetProperty("algorithm").GetString().Should().Be("ecdsa-p256-sha256");
        body.GetProperty("publicKeyThumbprint").GetString().Should().Be(_state.SignerFor("key-S").Thumbprint);
        body.TryGetProperty("rawKey", out _).Should().BeFalse();
        body.GetProperty("keyPrefix").ValueKind.Should().Be(JsonValueKind.Null);
        body.GetProperty("truncatedKey").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Then(@"""([^""]*)"" 只保存公鑰，沒有雜湊與前綴")]
    public async Task ThenOnlyPublicKeyStored(string alias)
    {
        var key = await KeyAsync(alias);

        key.CredentialType.Should().Be(CredentialType.Signature);
        key.KeyHash.Should().BeNull();
        key.KeyPrefix.Should().BeNull();
        key.KeyLastFour.Should().BeNull();
        key.PublicKeySpki.Should().Equal(_state.SignerFor(alias).PublicKeySpki);
    }

    [Then(@"""([^""]*)"" 的 KeyCreated 事件記錄憑證類型與 thumbprint")]
    public void ThenCreatedEvent(string alias)
    {
        using var payload = Db.RequireOutboxEvent("KeyCreated", _ctx.SeededKeys[alias]);

        payload.RootElement.GetProperty("credentialType").GetString().Should().Be("Signature");
        payload.RootElement.GetProperty("publicKeyThumbprint").GetString()
            .Should().Be(_state.SignerFor(alias).Thumbprint);
    }

    [Then(@"回應不含送出的公鑰欄位內容")]
    public void ThenInputNotEchoed()
    {
        foreach (var line in (_sentPublicKey ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                     .Where(line => !line.StartsWith("-----", StringComparison.Ordinal)))
        {
            _ctx.ResponseBody.Should().NotContain(line.Trim());
        }
    }

    [Then(@"新金鑰為簽章金鑰，thumbprint 為新公鑰的，不含 rawKey")]
    public void ThenRotatedKey()
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
        var newKey = Body.GetProperty("newKey");

        newKey.GetProperty("credentialType").GetString().Should().Be("Signature");
        newKey.GetProperty("algorithm").GetString().Should().Be("ecdsa-p256-sha256");
        newKey.GetProperty("publicKeyThumbprint").GetString().Should().Be(_state.SignerFor("rotated").Thumbprint);
        newKey.TryGetProperty("rawKey", out _).Should().BeFalse();
        newKey.GetProperty("keyPrefix").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Then(@"""([^""]*)"" 進入寬限期")]
    public async Task ThenRotating(string alias)
        => (await KeyAsync(alias)).Status.Should().Be(ApiKeyStatus.Rotating);

    [Then(@"scope ""([^""]*)"" 的簽章要求為(需要|不需要)")]
    public async Task ThenRequirement(string scope, string requirement)
        => (await Db.ScopeRegistryEntries.AsNoTracking().SingleAsync(s => s.ScopeName == scope))
            .RequiresSignature.Should().Be(requirement == "需要", _ctx.ResponseBody);

    [Then(@"系統記錄 scope ""([^""]*)"" 的簽章要求變更")]
    public async Task ThenRequirementEvent(string scope)
    {
        var rows = await Db.OutboxMessages.AsNoTracking()
            .Where(m => m.EventType == "ScopeSignatureRequirementChanged")
            .ToListAsync();

        var row = rows.Should().ContainSingle().Subject;
        // 無擁有者的 scope 沒有所屬租戶，記在保留租戶。
        row.TenantId.Should().Be("platform");
        using var payload = JsonDocument.Parse(row.Payload);
        payload.RootElement.GetProperty("scope").GetString().Should().Be(scope);
        payload.RootElement.GetProperty("required").GetBoolean().Should().BeTrue();
    }
}
