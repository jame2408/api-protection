using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

[Binding]
public class ValidateKeySteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;

    // 不落庫的金鑰字串在 Given 到 When 之間的暫存 — 這類場景沒有 SeededRawKeys 可查
    // （RevokeKeySteps._leakedPrefix 同型先例）。
    private string? _unseededKeyString;

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    // -------------------------------------------------------------------------
    // Given
    // -------------------------------------------------------------------------

    [Given(@"(Sandbox|Production) 金鑰 ""(.*)"" 狀態為 Active")]
    public async Task GivenActiveKeyOfEnvironment(string environment, string keyAlias)
    {
        _ctx.CurrentTenantId = "tenant-A";
        _ctx.AddSeedKey(keyAlias, environment: environment);
        await Db.SaveChangesAsync();
    }

    [Given(@"""(.*)"" 的 scopes 為 \[(.*)\]")]
    public async Task GivenKeyHasScopes(string keyAlias, string scopesRaw)
    {
        // Split/trim/unquote the raw bracket contents rather than a fixed-arity Cucumber
        // Expression pattern (Reqnroll's own suggestion for the redA log was hardcoded to
        // exactly 2 items): sibling @ignore'd scenarios in this same feature reuse this Given
        // with a 1-item list (line 25 "Rotating 金鑰在寬限期內仍可驗證") and a 2-item list
        // (line 17, this scenario) — a fixed {string},{string} pattern would only match the
        // latter.
        var scopes = scopesRaw
            .Split(',')
            .Select(s => s.Trim().Trim('"'))
            .ToArray();

        // Must mutate the entity the preceding "狀態為" Given already seeded, not call
        // AddSeedKey a second time under the same alias: SeededKeys/SeededRawKeys are Dictionary
        // indexers, so a second AddSeedKey call would simply repoint them at a brand-new row —
        // discarding whatever state/relations the first Given already set up (e.g. the Rotating
        // 金鑰在寬限期內仍可驗證 scenario sets Status=Rotating plus a successor back-reference on
        // the first row; a second seed leaves that row an orphan and re-points the alias at a
        // fresh Active-status row, so the scenario would validate the wrong key under the right
        // premise's name — the vacuous-green shape in lesson
        // 20260705-vacuous-green-scenario.md). Looking the id up via SeededKeys and re-fetching
        // as a tracked entity keeps this Given composable with whichever prior Given ran.
        var key = await Db.ApiKeys.SingleAsync(k => k.Id == _ctx.SeededKeys[keyAlias]);
        Db.Entry(key).Property(k => k.Scopes).CurrentValue = scopes;

        await Db.SaveChangesAsync();
    }

    // 覆寫 seed 好的 policy；以 production 的正規化形式寫入（裸 IP → /32）。
    [Given(@"""(.*)"" 的 IP 白名單為 \[(.*)\]")]
    public async Task GivenKeyHasIpAllowlist(string keyAlias, string entries)
    {
        var policy = await Db.AccessPolicies.SingleAsync(p => p.KeyId == _ctx.SeededKeys[keyAlias]);
        Db.Entry(policy).Property(p => p.IpAllowlist).CurrentValue = JsonSerializer
            .Deserialize<string[]>($"[{entries}]")!
            .Select(entry => CidrRange.Parse(entry).Value.Value)
            .ToList();

        await Db.SaveChangesAsync();
    }

    // Layer 1 場景不 seed 任何金鑰。除前綴外一切合法（含對新前綴重算的 checksum）——否則
    // checksum 檢查會一併攔下它，拿掉前綴檢查本場景仍綠。
    [Given(@"一個前綴不合法的金鑰字串")]
    public void GivenAKeyStringWithInvalidPrefix()
    {
        var body = "xyz_" + CreateUnpersistedRawKey()[ApiKeyFormat.Prefix.Length..^5];
        _unseededKeyString = $"{body}_{ApiKeyFormat.ComputeChecksum(body)}";
    }

    [Given(@"一個 checksum 不合法的金鑰字串")]
    public void GivenAKeyStringWithInvalidChecksum()
    {
        var rawKey = CreateUnpersistedRawKey();
        var lastChar = rawKey[^1] == '0' ? '1' : '0';
        _unseededKeyString = rawKey[..^1] + lastChar;
    }

    // 走正式產生路徑但不落庫：格式與 checksum 由 domain 決定，不在測試端另抄一份格式。
    private string CreateUnpersistedRawKey()
    {
        var (_, rawKey) = ApiKey.Create(
            consumerId: "any-consumer",
            tenantId: "tenant-A",
            name: "unpersisted",
            environment: "Production",
            scopes: ["orders:read"],
            expiresAt: DateTimeOffset.UtcNow.AddDays(30),
            policyId: Guid.NewGuid(),
            hasher: _ctx.ServiceScope!.ServiceProvider.GetRequiredService<IApiKeyHasher>());
        return rawKey;
    }

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    // 格式與 checksum 都合法但從未落庫：能通過 Layer 1，只在雜湊查找落空。
    [When(@"Gateway 以格式合法但雜湊不匹配的金鑰、來源 IP ""(.*)""、requestedScope ""(.*)"" 呼叫驗證")]
    public async Task WhenGatewayCallsValidateWithUnknownKey(string sourceIp, string requestedScope)
    {
        _unseededKeyString = CreateUnpersistedRawKey();
        await WhenGatewayCallsValidateWithUnseededString(sourceIp, requestedScope);
    }

    // 沒指定 Gateway 環境的步驟，視為與金鑰同一環境。
    [When(@"Gateway 以 ""(.*)"" 的完整金鑰、來源 IP ""(.*)""、requestedScope ""(.*)"" 呼叫驗證")]
    public async Task WhenGatewayCallsValidate(string keyAlias, string sourceIp, string requestedScope)
    {
        var environment = await Db.ApiKeys.AsNoTracking()
            .Where(k => k.Id == _ctx.SeededKeys[keyAlias]).Select(k => k.Environment).SingleAsync();
        await WhenGatewayOfEnvironmentCallsValidate(environment, keyAlias, sourceIp, requestedScope);
    }

    [When(@"(Sandbox|Production) 環境的 Gateway 以 ""(.*)"" 的完整金鑰、來源 IP ""(.*)""、requestedScope ""(.*)"" 呼叫驗證")]
    public async Task WhenGatewayOfEnvironmentCallsValidate(
        string environment, string keyAlias, string sourceIp, string requestedScope)
    {
        // Gateway-as-caller (Data Plane, api-spec.md §4) authenticates as the System role —
        // same token-issuance precedent as LockKeySteps.WhenSystemLocksKey.
        _ctx.AuthenticateAs(TestTokenFactory.CreateKeyValidatorToken());

        var rawKey = _ctx.SeededRawKeys[keyAlias];

        _ctx.Response = await _ctx.Client.PostAsJsonAsync(
            ValidateKeyEndpoint.Route,
            new ValidateKeyEndpoint.Request(
                ApiKey: rawKey,
                SourceIp: sourceIp,
                RequestedScope: requestedScope,
                Environment: environment,
                RequestId: null));

        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    // Distinct step text from WhenGatewayCallsValidate ("以 "(.*)" 的完整金鑰" points at a
    // seeded alias) — Layer 1 scenarios have no seed to alias, they send the Given string as-is.
    [When(@"Gateway 以該金鑰字串、來源 IP ""(.*)""、requestedScope ""(.*)"" 呼叫驗證")]
    public async Task WhenGatewayCallsValidateWithUnseededString(string sourceIp, string requestedScope)
    {
        _ctx.AuthenticateAs(TestTokenFactory.CreateKeyValidatorToken());

        _ctx.Response = await _ctx.Client.PostAsJsonAsync(
            ValidateKeyEndpoint.Route,
            new ValidateKeyEndpoint.Request(
                ApiKey: _unseededKeyString!,
                SourceIp: sourceIp,
                RequestedScope: requestedScope,
                Environment: "Production",
                RequestId: null));

        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    [When(@"非 System 角色以 ""(.*)"" 的完整金鑰、來源 IP ""(.*)""、requestedScope ""(.*)"" 呼叫驗證")]
    public async Task WhenNonSystemRoleCallsValidate(string keyAlias, string sourceIp, string requestedScope)
    {
        // TenantAdmin 取金鑰所屬租戶：確保被拒的原因是角色，而非租戶不符。
        _ctx.AuthenticateAs(TestTokenFactory.CreateTenantAdminToken(tenantId: _ctx.CurrentTenantId));

        _ctx.Response = await _ctx.Client.PostAsJsonAsync(
            ValidateKeyEndpoint.Route,
            new ValidateKeyEndpoint.Request(
                ApiKey: _ctx.SeededRawKeys[keyAlias],
                SourceIp: sourceIp,
                RequestedScope: requestedScope,
                Environment: "Production",
                RequestId: null));

        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    // -------------------------------------------------------------------------
    // Then
    // -------------------------------------------------------------------------

    [Then(@"驗證通過，valid 為 true")]
    public void ThenValidationSucceeds()
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK);

        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        doc.RootElement.GetProperty("valid").GetBoolean().Should().BeTrue();
    }

    // 扁平失敗 body（2026-07-26 裁決，非 RFC 9457）——ProblemAssertions 不適用，直接讀
    // JsonDocument 欄位，比照 RevokeKeySteps 讀 _ctx.ResponseBody 的既有寫法。
    [Then(@"驗證失敗，errorCode 為 ""(.*)""，httpStatusHint 為 (.*)")]
    public void ThenValidationFails(string expectedErrorCode, int expectedHttpStatusHint)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK);

        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        var root = doc.RootElement;

        root.GetProperty("valid").GetBoolean().Should().BeFalse();
        root.GetProperty("errorCode").GetString().Should().Be(expectedErrorCode);
        root.GetProperty("httpStatusHint").GetInt32().Should().Be(expectedHttpStatusHint);
    }

    // 授權層在 handler 之前攔下，回的是 RFC 9457（非本端點業務失敗的扁平 body）。
    [Then(@"呼叫被拒絕，回應為 403 FORBIDDEN")]
    public void ThenCallIsForbidden()
    {
        ProblemAssertions.RequireProblem(
            _ctx.Response!, _ctx.ResponseBody!, HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    [Then(@"回應包含 keyId、tenantId、consumerId、environment、scopes、rateLimitConfig")]
    public void ThenResponseContainsMetadata()
    {
        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        var root = doc.RootElement;

        // Locks the actual wire values (ADR-006 convention), not just field presence — this
        // scenario seeds exactly one alias, so the sole SeededKeys entry is the expected match.
        root.GetProperty("keyId").GetGuid().Should().Be(_ctx.SeededKeys.Values.Single());
        root.GetProperty("tenantId").GetString().Should().Be(_ctx.CurrentTenantId);
        root.GetProperty("consumerId").GetString().Should().Be("any-consumer");
        root.GetProperty("environment").GetString().Should().Be("Production");
        root.GetProperty("scopes").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo(["orders:read", "orders:write"]);

        // seed 的 policy 帶系統預設值（api-spec.md §3.3.1）。
        var rateLimit = root.GetProperty("rateLimitConfig");
        rateLimit.GetProperty("quotaLimit").GetInt32().Should().Be(10000);
        rateLimit.GetProperty("quotaPeriod").GetString().Should().Be("PT1H");
        rateLimit.GetProperty("rateLimit").GetInt32().Should().Be(100);
        rateLimit.GetProperty("burstLimit").GetInt32().Should().Be(150);
    }
}
