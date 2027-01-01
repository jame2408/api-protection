using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.FunctionalTests.Signatures;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.Monitoring.EvaluateSecurityAlerts;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TenantManagement.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>How an AI agent's token is told apart and what it may reach (ADR-062).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed partial class AgentAccessTests(MessagingFixture fixture)
{
    private const string Read = "/api/v1/scopes";
    private const string AuditLogs = "/api/v1/tenants/tenant-1/audit-logs";

    // sub、role、tenantId、iat、exp 由工廠或這裡補齊；各案例只寫和 client 有關的欄位。
    public static TheoryData<string> UnusableClientClaims =>
    [
        """ "client_id":"ai-assistant","azp":"admin-console" """,
        """ "client_id":1 """,
        """ "client_id":null """,
        """ "azp":["ai-assistant"] """,
        """ "client_id":["ai-assistant","admin-console"] """,
        """ "client_id":"ai-assistant","client_id":"admin-console" """,
        """ "client_id":"admin-console","client_id":"admin-console" """,
    ];

    [Theory]
    [MemberData(nameof(UnusableClientClaims))]
    public async Task ATokenWhoseClientCannotBeTold_IsRefused(string clientClaims)
    {
        await using var host = AgentHost();

        var status = await StatusAsync(host, Token(clientClaims));

        status.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData(""" "client_id":"ai-assistant","azp":"ai-assistant" """)]
    [InlineData(""" "azp":"ai-assistant" """)]
    [InlineData(""" "client_id":"admin-console" """)]
    [InlineData(""" "azp":"admin-console","scope":{"client_id":2} """)]
    public async Task ATokenThatNamesOneRegisteredClient_IsAccepted(string clientClaims)
    {
        await using var host = AgentHost();

        var status = await StatusAsync(host, Token(clientClaims));

        status.Should().Be(HttpStatusCode.OK);
    }

    // 不含陣列的 azp：驗證函式庫本來就拒收。
    [Theory]
    [InlineData(""" "client_id":"ai-assistant","azp":"admin-console" """)]
    [InlineData(""" "client_id":1 """)]
    [InlineData(""" "client_id":["ai-assistant","admin-console"] """)]
    [InlineData(""" "client_id":"ai-assistant","client_id":"admin-console" """)]
    public async Task WithoutAnyClientList_TheClientClaimsAreNotLookedAt(string clientClaims)
    {
        var status = await StatusAsync(fixture.Factory, Token(clientClaims));

        status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ARefusalToAnAgent_IsASecurityEvent()
    {
        var events = new RecordedEvents();
        await using var host = AgentHost().WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services =>
            {
                services.RemoveAll<ISecurityEventRecorder>();
                services.AddSingleton<ISecurityEventRecorder>(events);
            }));

        await StatusAsync(host, TestTokenFactory.CreateAgentToken(sub: "agent-refused"), AuditLogs);

        events.All.Should().ContainSingle(e => e.Type == SecurityEventTypes.RoleDenied)
            .Which.Should().BeEquivalentTo(new
            {
                Reason = "agent_not_allowed",
                Subject = "agent-refused",
                Agent = TestTokenFactory.AgentClient,
                TargetTenantId = "tenant-1",
                Route = "/api/v1/tenants/{tenantId}/audit-logs",
            });
    }

    // 權杖自己寫的 agent 不算數：人的權杖不會因此受限，AI 的權杖也不能靠它改名。
    [Theory]
    [InlineData("agent")]
    [InlineData("Agent")]
    public async Task AnAgentClaimInTheToken_DoesNotMakeAPersonAnAgent(string claim)
    {
        await using var host = AgentHost();
        var token = TestTokenFactory.CreateTokenWith("TenantAdmin", new Dictionary<string, object>
        {
            ["client_id"] = TestTokenFactory.HumanClient,
            [claim] = TestTokenFactory.AgentClient,
        });

        var status = await StatusAsync(host, token, AuditLogs);

        status.Should().Be(HttpStatusCode.OK);
    }

    // claim 名稱只差大小寫也不能被當成標記。
    [Theory]
    [InlineData("agent")]
    [InlineData("Agent")]
    [InlineData("AGENT")]
    public async Task InOidcMode_TheClientTellsTheAgent_NotAClaimInTheToken(string claim)
    {
        await using var idp = await FakeIdentityProvider.StartAsync();
        await using var host = AgentHost().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jwt:SigningKey", string.Empty);
            builder.UseSetting("Jwt:Authority", idp.Issuer);
            builder.UseSetting("Jwt:Audience", FakeIdentityProvider.Audience);
        });
        string Token(string client)
        {
            var claims = idp.Claims();
            claims["azp"] = client;
            claims[claim] = TestTokenFactory.AgentClient;
            return idp.Sign(claims);
        }

        var person = await StatusAsync(host, Token(TestTokenFactory.HumanClient), AuditLogs);
        var agent = await StatusAsync(host, Token(TestTokenFactory.AgentClient), AuditLogs);

        person.Should().Be(HttpStatusCode.OK);
        agent.Should().Be(HttpStatusCode.Forbidden);
    }

    public static TheoryData<string[]> RolesAnAgentCannotActFor =>
    [
        ["KeyValidator"],
        ["LeakReporter"],
        ["KeyLocker"],
        ["System"],
        ["TenantAdmin", "KeyValidator"],
        ["TenantAdmin", "System"],
        ["Consumer", "PlatformAdmin"],
    ];

    // 開放與沒開放的端點都一樣擋：含系統帳號自己的端點。
    [Theory]
    [MemberData(nameof(RolesAnAgentCannotActFor))]
    public async Task AnAgentActingForAnotherRole_IsRefusedEverywhere(string[] roles)
    {
        await using var host = AgentHost();
        var token = TestTokenFactory.CreateTokenWith(
            roles, new Dictionary<string, object> { ["client_id"] = TestTokenFactory.AgentClient });
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        foreach (var (method, url) in new[]
                 {
                     (HttpMethod.Get, Read),
                     (HttpMethod.Post, "/api/internal/v1/validate-key"),
                     (HttpMethod.Post, "/internal/security/leaked-keys"),
                     (HttpMethod.Post, $"/internal/keys/{Guid.NewGuid()}/lock"),
                     (HttpMethod.Post, $"/api/v1/tenants/tenant-1/keys/{Guid.NewGuid()}/suspend"),
                 })
        {
            using var request = new HttpRequestMessage(method, url)
            {
                Content = method == HttpMethod.Post ? JsonContent.Create(new { }) : null,
            };
            using var response = await client.SendAsync(request);

            (await response.Content.ReadAsStringAsync()).Should().Contain("AGENT_NOT_ALLOWED", url);
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden, url);
        }
    }

    // 它不是登記的 AI，也不是登記的人用 client。
    [Theory]
    [InlineData("AI-Assistant")]
    [InlineData("AI-ASSISTANT")]
    [InlineData("Admin-Console")]
    [InlineData("")]
    public async Task AClientWrittenInAnotherCase_IsNotRegistered(string client)
    {
        await using var host = AgentHost();
        var token = TestTokenFactory.CreateTokenWith(
            "TenantAdmin", new Dictionary<string, object> { ["client_id"] = client });

        var status = await StatusAsync(host, token);

        status.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("TenantAdmin")]
    [InlineData("Consumer")]
    [InlineData("PlatformAdmin")]
    [InlineData("SecurityAdmin")]
    public async Task APersonsTokenWithoutAClient_IsRefused_OnlyWhileAgentsAreToldApart(string role)
    {
        await using var host = AgentHost();
        var token = TestTokenFactory.CreateTokenWith(role, new Dictionary<string, object>());

        var enabled = await StatusAsync(host, token);
        var disabled = await StatusAsync(fixture.Factory, token);

        enabled.Should().Be(HttpStatusCode.Unauthorized);
        disabled.Should().Be(HttpStatusCode.OK);
    }

    // 系統帳號不受 Jwt:HumanClients 限制；兼帶人員角色的不算系統帳號。
    [Theory]
    [InlineData(null, "KeyValidator", HttpStatusCode.OK)]
    [InlineData("gateway-client", "KeyValidator", HttpStatusCode.OK)]
    [InlineData("gateway-client", "TenantAdmin", HttpStatusCode.Unauthorized)]
    public async Task AMachineToken_NeedsNoRegisteredClient(string? client, string role, HttpStatusCode expected)
    {
        await using var host = AgentHost();
        var claims = client is null
            ? new Dictionary<string, object>()
            : new Dictionary<string, object> { ["client_id"] = client };
        var token = TestTokenFactory.CreateTokenWith(
            role == "TenantAdmin" ? new[] { role, "KeyValidator" } : role, claims);
        using var http = host.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await http.PostAsJsonAsync(
            "/api/internal/v1/validate-key",
            new { apiKey = "not-a-key", sourceIp = "203.0.113.1", requestedScope = "orders:read", environment = "Production" });

        response.StatusCode.Should().Be(expected);
    }

    // 沒有啟用 AI 時也一樣：權杖自帶的 agent 不能寫進事件。
    [Theory]
    [InlineData("agent")]
    [InlineData("Agent")]
    public async Task AnAgentClaimInTheToken_NeverReachesAnEvent(string claim)
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestTokenFactory.CreatePlatformAdminToken());
        var name = $"agent-claim-{Guid.NewGuid():N}";
        using var created = await client.PostAsJsonAsync("/api/v1/admin/tenants", new { name });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var tenantId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("tenantId").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestTokenFactory.CreateTokenWith(
                "TenantAdmin", new Dictionary<string, object> { [claim] = "ai-assistant" }, tenantId: tenantId));

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/consumers", new { name, description = "agent claim" });

        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        using var scope = fixture.Factory.Services.CreateScope();
        var actors = await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages
            .Where(m => m.EventType == "ConsumerRegistered" && m.TenantId == tenantId)
            .Select(m => m.Actor)
            .ToListAsync();
        actors.Should().ContainSingle().Which.Should().NotContain("ai-assistant");
    }

    // 省略類型時以解析後的實際類型判定：scope 需要簽章就是簽章金鑰，AI 可以建立。
    [Fact]
    public async Task AnAgentOmittingTheCredentialType_GetsASignatureKey_WhenTheScopeNeedsOne()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var scopeName = $"agent:{Guid.NewGuid():N}";
        await using var host = AgentHost();
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Tenants.Add(Tenant.Create(tenantId, tenantId, DateTimeOffset.UtcNow));
            db.Consumers.Add(Consumer.Create($"{tenantId}-consumer", tenantId, "agent", null, DateTimeOffset.UtcNow));
            db.ScopeRegistryEntries.Add(new ScopeRegistryEntry(scopeName) { RequiresSignature = true });
            await db.SaveChangesAsync();
        }

        using var signer = new TestSigner();
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestTokenFactory.CreateAgentToken(tenantId: tenantId));

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/consumers/{tenantId}-consumer/keys",
            new
            {
                name = "agent-key",
                environment = "Sandbox",
                scopes = new[] { scopeName },
                expiresAt = DateTimeOffset.UtcNow.AddDays(30),
                publicKey = signer.PublicKeyPem,
            });

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.Created, body);
        body.Should().Contain("\"credentialType\":\"Signature\"");
    }

    // 一併暫停輪替的另一把也碰不到 Production。
    [Fact]
    public async Task AnAgentSuspendingARotationPair_LeavesProductionKeysAlone()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        await using var host = AgentHost();
        var (old, successor) = await SeedRotationAsync(host, tenantId, "Production");
        using var client = Client(host, TestTokenFactory.CreateAgentToken(tenantId: tenantId));

        foreach (var keyId in new[] { old, successor })
        {
            using var response = await client.PostAsJsonAsync(
                $"/api/v1/tenants/{tenantId}/keys/{keyId}/suspend",
                new { reason = "agent", includeRotationPair = true });

            (await response.Content.ReadAsStringAsync()).Should().Contain("AGENT_SANDBOX_ONLY");
        }

        using var scope = host.Services.CreateScope();
        var statuses = await scope.ServiceProvider.GetRequiredService<AppDbContext>().ApiKeys
            .Where(k => k.TenantId == tenantId).Select(k => k.Status).ToListAsync();
        statuses.Should().BeEquivalentTo([ApiKeyStatus.Rotating, ApiKeyStatus.Active]);
    }

    // 順序是「存在 → 歸屬 → AI 限制 → 狀態」：看不到的金鑰不透露它的環境。
    [Fact]
    public async Task ExistenceAndOwnership_AreJudgedBeforeTheAgentLimit()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        await using var host = AgentHost();
        var (old, _) = await SeedRotationAsync(host, tenantId, "Production");
        using var owner = Client(host, TestTokenFactory.CreateAgentToken(tenantId: tenantId));
        using var stranger = Client(host, TestTokenFactory.CreateAgentToken(
            "Consumer", tenantId: tenantId, consumerId: "someone-else"));

        using var missing = await owner.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/keys/{Guid.NewGuid()}/revoke", new { reason = "agent" });
        using var others = await stranger.PostAsJsonAsync($"/api/v1/tenants/{tenantId}/keys/{old}/rotate", new { });
        // Rotating 的金鑰不能再輪替，但先回 AI 的限制。
        using var wrongState = await owner.PostAsJsonAsync($"/api/v1/tenants/{tenantId}/keys/{old}/rotate", new { });

        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await others.Content.ReadAsStringAsync()).Should().Contain("\"FORBIDDEN\"");
        (await wrongState.Content.ReadAsStringAsync()).Should().Contain("AGENT_SANDBOX_ONLY");
    }

    private static async Task<(Guid Old, Guid Successor)> SeedRotationAsync(
        WebApplicationFactory<Program> host, string tenantId, string environment)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IApiKeyHasher>();
        var consumerId = $"{tenantId}-consumer";
        db.Tenants.Add(Tenant.Create(tenantId, tenantId, DateTimeOffset.UtcNow));
        db.Consumers.Add(Consumer.Create(consumerId, tenantId, "agent", null, DateTimeOffset.UtcNow));

        var (old, successor) = (NewKey("old"), NewKey("new"));
        db.ApiKeys.AddRange(old, successor);
        db.Entry(old).Property(k => k.Status).CurrentValue = ApiKeyStatus.Rotating;
        db.Entry(old).Property(k => k.SuccessorKeyId).CurrentValue = successor.Id;
        db.Entry(successor).Property(k => k.PredecessorKeyId).CurrentValue = old.Id;
        await db.SaveChangesAsync();

        return (old.Id, successor.Id);

        ApiKey NewKey(string name) => ApiKey.Create(
            consumerId, tenantId, name, environment, ["orders:read"], DateTimeOffset.UtcNow.AddDays(30),
            Guid.NewGuid(), hasher).key;
    }

    private static HttpClient Client(WebApplicationFactory<Program> host, string token)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    // ADR-062 §2 的清單。要開放新端點，先改 ADR。
    private static readonly string[] OpenToAgents =
    [
        "ListScopes", "GetKeyPolicy", "ListConsumers", "GetConsumer", "ListConsumerKeys", "SearchKeys", "GetKey",
        "GetKeyAccessPolicy", "CreateApiKey", "RotateKey", "SuspendKey", "ResumeKey", "RevokeKey",
    ];

    [Fact]
    public void TheEndpointsOpenToAgents_AreExactlyThoseOfTheAdr()
    {
        var open = Endpoints(fixture.Factory)
            .Where(e => e.Metadata.GetMetadata<AllowsAgentsMetadata>() is not null)
            .Select(e => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName);

        open.Should().BeEquivalentTo(OpenToAgents);
    }

    // 沒有標明開放的端點（含之後新增的）一律拒絕：逐一打過去。
    [Fact]
    public async Task EveryEndpointWithoutTheMark_RefusesAnAgent()
    {
        await using var host = AgentHost();
        using var client = Client(host, TestTokenFactory.CreateAgentToken());
        var closed = Endpoints(host)
            .Where(e => e.Metadata.GetMetadata<AllowsAgentsMetadata>() is null)
            // 健康檢查沒有限定方法。
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(method => (Method: new HttpMethod(method), Route: e.RoutePattern.RawText!)))
            .ToList();
        closed.Should().HaveCountGreaterThan(30);

        foreach (var (method, route) in closed)
        {
            var url = RouteParameter().Replace(
                route, m => m.Groups[1].Value == "tenantId" ? "tenant-1" : Guid.NewGuid().ToString());
            using var request = new HttpRequestMessage(method, url)
            {
                Content = method == HttpMethod.Get || method == HttpMethod.Delete ? null : JsonContent.Create(new { }),
            };
            using var response = await client.SendAsync(request);

            (await response.Content.ReadAsStringAsync()).Should().Contain("AGENT_NOT_ALLOWED", $"{method} {route}");
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {route}");
        }
    }

    [GeneratedRegex(@"\{(\w+)[^}]*\}")]
    private static partial Regex RouteParameter();

    private static IEnumerable<RouteEndpoint> Endpoints(WebApplicationFactory<Program> host)
        => host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();

    // 開關是 Jwt:HumanClients：AI 清單空了或鍵名打錯，原本的 AI 權杖是 401，不會變成本人。
    [Theory]
    [InlineData(null)]
    [InlineData("Jwt:AgentClient:0")]
    public async Task WithoutAnyAgentListed_AFormerAgentIsRefused_NotTreatedAsThePerson(string? misspelled)
    {
        await using var host = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jwt:HumanClients:0", TestTokenFactory.HumanClient);
            if (misspelled is not null)
                builder.UseSetting(misspelled, TestTokenFactory.AgentClient);
        });

        var former = await StatusAsync(host, TestTokenFactory.CreateAgentToken());
        var person = await StatusAsync(host, TestTokenFactory.CreateTokenWith(
            "TenantAdmin", new Dictionary<string, object> { ["client_id"] = TestTokenFactory.HumanClient }));
        var unnamed = await StatusAsync(host, TestTokenFactory.CreateTenantAdminToken());

        former.Should().Be(HttpStatusCode.Unauthorized);
        person.Should().Be(HttpStatusCode.OK);
        unnamed.Should().Be(HttpStatusCode.Unauthorized);
    }

    // 被端點限制擋下的請求到不了租戶檢查，跨租戶的嘗試要在這裡認出來。
    [Fact]
    public async Task AnAgentTurnedAwayFromAnotherTenant_IsRecordedAsACrossTenantAttempt()
    {
        var events = new RecordedEvents();
        await using var host = RecordingHost(events);

        await StatusAsync(
            host, TestTokenFactory.CreateAgentToken(sub: "agent-roaming"), "/api/v1/tenants/tenant-2/audit-logs");

        events.All.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Type = SecurityEventTypes.CrossTenantDenied,
            Reason = "tenant",
            Subject = "agent-roaming",
            TargetTenantId = "tenant-2",
        });
    }

    [Fact]
    public async Task ThatAttempt_RaisesTheCrossTenantAlert()
    {
        var subject = $"agent-{Guid.NewGuid():N}";
        await using var host = AgentHost();

        await StatusAsync(host, TestTokenFactory.CreateAgentToken(sub: subject), "/api/v1/tenants/tenant-2/audit-logs");

        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
        var evaluated = await ActivatorUtilities
            .CreateInstance<EvaluateSecurityAlertsHandler>(scope.ServiceProvider).HandleAsync();
        evaluated.Value.Errors.Should().BeEmpty();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var alerts = await db.SecurityEventAlerts.AsNoTracking().Where(a => a.Target == subject).ToListAsync();
        await db.SecurityEventAlerts.Where(a => a.Target == subject).ExecuteDeleteAsync();
        await db.SecurityEvents.Where(e => e.Subject == subject).ExecuteDeleteAsync();
        alerts.Should().ContainSingle().Which.Type.Should().Be("CROSS_TENANT_ATTEMPT");
    }

    // 同一個人、同一分鐘、兩個 AI：要分得出是哪一個，不能併成一列。
    [Fact]
    public async Task SecurityEvents_NameTheAgent_AndDoNotMergeTwoAgents()
    {
        var subject = $"agent-{Guid.NewGuid():N}";
        await using var host = AgentHost().WithWebHostBuilder(
            builder => builder.UseSetting("Jwt:AgentClients:1", "another-assistant"));
        foreach (var client in new[] { TestTokenFactory.AgentClient, "another-assistant" })
        {
            await StatusAsync(host, TestTokenFactory.CreateTokenWith(
                "TenantAdmin", new Dictionary<string, object> { ["client_id"] = client }, subject), AuditLogs);
        }

        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
        using var security = Client(host, TestTokenFactory.CreateTokenWith(
            "SecurityAdmin", new Dictionary<string, object> { ["client_id"] = TestTokenFactory.HumanClient },
            "security-admin-1", tenantId: null));
        var body = await security.GetFromJsonAsync<JsonElement>($"/api/v1/admin/security-events?subject={subject}");
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SecurityEvents
            .Where(e => e.Subject == subject).ExecuteDeleteAsync();

        body.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("agent").GetString())
            .Should().BeEquivalentTo(TestTokenFactory.AgentClient, "another-assistant");
    }

    // 簽章是對的，只是 client 沒登記：原因分開記，不算偽造；回應不透露送來的 client。
    [Fact]
    public async Task AnUnknownClient_HasItsOwnReason_AndIsNotEchoed()
    {
        var events = new RecordedEvents();
        await using var host = RecordingHost(events);
        using var client = Client(host, TestTokenFactory.CreateTokenWith(
            "TenantAdmin", new Dictionary<string, object> { ["client_id"] = "some-new-tool" }));

        using var response = await client.GetAsync(Read);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var answer = await response.Content.ReadAsStringAsync() + response.Headers + response.Content.Headers;
        answer.Should().NotContain("some-new-tool");
        events.All.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new { Type = SecurityEventTypes.TokenRejected, Reason = "unknown_client", Agent = (string?)null });
    }

    // 由 Handler 判定的拒絕（不是中介層）一樣要記。
    [Theory]
    [InlineData("Production", "revoke", "agent_sandbox_only")]
    [InlineData("Sandbox", "rotate", "agent_signature_key_only")]
    public async Task ARefusalByAHandler_IsASecurityEvent(string environment, string action, string reason)
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var events = new RecordedEvents();
        await using var host = RecordingHost(events);
        // 輪替配對裡的新金鑰是 Active 的 Bearer 金鑰。
        var (_, active) = await SeedRotationAsync(host, tenantId, environment);
        using var client = Client(host, TestTokenFactory.CreateAgentToken(tenantId: tenantId));

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/keys/{active}/{action}", new { reason = "agent" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        events.All.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Type = SecurityEventTypes.RoleDenied,
            Reason = reason,
            Agent = TestTokenFactory.AgentClient,
            TargetTenantId = tenantId,
        });
    }

    // 順序是「AI 限制 → 狀態」：狀態本來就不允許的操作，AI 得到的仍是自己的限制。
    [Theory]
    [InlineData("resume", ApiKeyStatus.Active)]
    [InlineData("suspend", ApiKeyStatus.Suspended)]
    [InlineData("revoke", ApiKeyStatus.Revoked)]
    public async Task TheAgentLimit_IsJudgedBeforeTheState(string action, ApiKeyStatus status)
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        await using var host = AgentHost();
        var (_, keyId) = await SeedRotationAsync(host, tenantId, "Production");
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var key = await db.ApiKeys.SingleAsync(k => k.Id == keyId);
            db.Entry(key).Property(k => k.Status).CurrentValue = status;
            await db.SaveChangesAsync();
        }

        using var client = Client(host, TestTokenFactory.CreateAgentToken(tenantId: tenantId));

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/keys/{keyId}/{action}", new { reason = "agent" });

        (await response.Content.ReadAsStringAsync()).Should().Contain("AGENT_SANDBOX_ONLY");
    }

    private WebApplicationFactory<Program> RecordingHost(RecordedEvents events)
        => AgentHost().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISecurityEventRecorder>();
            services.AddSingleton<ISecurityEventRecorder>(events);
        }));

    // 設定檔會重新載入：辨識與限制都以啟動時的清單為準，不能一個用舊的、一個用新的。
    [Fact]
    public async Task ListsRemovedBeforeTheFirstRequest_StillLimitTheAgent()
    {
        await using var host = AgentHost();
        var configuration = host.Services.GetRequiredService<IConfiguration>();
        configuration["Jwt:AgentClients:0"] = null;
        configuration["Jwt:HumanClients:0"] = null;
        using var client = Client(host, Token(""" "client_id":"ai-assistant" """));

        using var response = await client.GetAsync(AuditLogs);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData(true, "is on (human clients: 1, agent clients: 1)")]
    [InlineData(false, "is off (human clients: 0, agent clients: 0)")]
    public async Task TheStartupLog_SaysWhetherAgentsAreToldApart(bool configured, string expected)
    {
        var log = new CapturingLoggerProvider();
        await using var host = (configured ? AgentHost() : fixture.Factory).WithWebHostBuilder(
            builder => builder.ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(log)));

        _ = host.Services;

        log.Entries.Should().ContainSingle(
            e => e.Message.Contains("Telling AI agents apart", StringComparison.Ordinal)
                 && e.Message.Contains(expected, StringComparison.Ordinal));
    }

    private WebApplicationFactory<Program> AgentHost()
        => fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jwt:AgentClients:0", TestTokenFactory.AgentClient);
            builder.UseSetting("Jwt:HumanClients:0", TestTokenFactory.HumanClient);
        });

    // 重複的欄位與非字串值無法用 claim 字典組出來，所以自己組 payload。
    private static string Token(string clientClaims)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        return TestTokenFactory.SignPayload(Encoding.UTF8.GetBytes(
            $$"""{"sub":"user-1","role":"TenantAdmin","tenantId":"tenant-1","iat":{{now}},"exp":{{now + 600}},{{clientClaims}}}"""));
    }

    private static async Task<HttpStatusCode> StatusAsync(
        WebApplicationFactory<Program> host, string token, string url = Read)
    {
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.GetAsync(url);

        return response.StatusCode;
    }

    private sealed class RecordedEvents : ISecurityEventRecorder
    {
        public ConcurrentQueue<SecurityEvent> All { get; } = new();

        public void Record(SecurityEvent securityEvent) => All.Enqueue(securityEvent);
    }
}
