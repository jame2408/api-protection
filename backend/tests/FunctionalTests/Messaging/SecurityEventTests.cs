using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Rejected and cross-tenant calls end up in the security event log (api-spec.md §3.8).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class SecurityEventTests(MessagingFixture fixture) : IAsyncLifetime
{
    private const string Events = "/api/v1/admin/security-events";
    private const string Sessions = "/api/v1/console/sessions";
    private const string Validate = "/api/internal/v1/validate-key";
    private const string TenantKeys = "/api/v1/tenants/{tenantId}/keys";
    private static readonly string[] OrderScopes = ["orders:read"];

    public async Task InitializeAsync()
    {
        await FlushAsync();
        await ClearAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task RejectedTokens_AreRecordedByReason_WithoutASubject()
    {
        string?[] tokens =
        [
            null,
            TestTokenFactory.CreateExpiredToken(),
            TestTokenFactory.CreateTokenSignedWithAnotherKey(),
            "not-a-token",
            TestTokenFactory.CreateSecurityAdminToken(sub: ""),
            TestTokenFactory.CreateSecurityAdminToken(sub: new string('a', 201)),
        ];

        foreach (var token in tokens)
        {
            (await SendAsync(HttpMethod.Get, "/api/v1/tenants/tenant-1/keys", token))
                .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        var events = await EventsAsync("?type=TOKEN_REJECTED");
        events.Select(e => $"{Text(e, "reason")}:{e.GetProperty("count").GetInt32()}").Should().BeEquivalentTo(
            "missing:1", "expired:1", "invalid_signature:1", "invalid:1", "invalid_claims:2");
        events.Should().OnlyContain(e => Text(e, "subject") == null && Text(e, "route") == TenantKeys
                                         && Text(e, "method") == "GET");
    }

    [Fact]
    public async Task RepeatedRejections_ShareOneRow_AndKeepOnlyTheLastUserAgent()
    {
        foreach (var agent in new[] { "a", "b", "c" })
        {
            using var client = fixture.Factory.CreateClient();
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", agent + new string('x', 300));
            using var response = await client.GetAsync("/api/v1/scopes");
            if (agent == "b")
                await FlushAsync();
        }

        await FlushAsync();
        await SendAsync(HttpMethod.Get, "/api/v1/scopes", token: null);

        var row = (await EventsAsync("?type=TOKEN_REJECTED")).Should().ContainSingle().Subject;
        row.GetProperty("count").GetInt32().Should().Be(4);
        Text(row, "userAgent").Should().Be("c" + new string('x', 255));
    }

    [Fact]
    public async Task RoleAndTenantRefusals_AreRecordedAgainstTheCaller()
    {
        var consumer = TestTokenFactory.CreateConsumerToken(sub: "intruder", tenantId: "tenant-1");

        (await SendAsync(HttpMethod.Get, Events, consumer)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(HttpMethod.Get, "/api/v1/tenants/tenant-2/consumers/consumer-1/keys", consumer))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var events = await EventsAsync("?subject=intruder");
        events.Select(e => (Text(e, "type"), Text(e, "tenantId"), Text(e, "targetTenantId"), Text(e, "role")))
            .Should().BeEquivalentTo(
            [
                ("ROLE_DENIED", "tenant-1", (string?)null, "Consumer"),
                ("CROSS_TENANT_DENIED", "tenant-1", "tenant-2", "Consumer"),
            ]);
    }

    [Theory]
    [InlineData("tenant-2", "CROSS_TENANT_DENIED", "tenant")]
    [InlineData("tenant-1", "ROLE_DENIED", null)]
    public async Task ARoleRefusalInAnotherTenant_IsACrossTenantAttempt(string tenant, string type, string? reason)
    {
        var consumer = TestTokenFactory.CreateConsumerToken(sub: "prober", tenantId: "tenant-1");

        (await SendAsync(HttpMethod.Get, $"/api/v1/tenants/{tenant}/alerts", consumer))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var row = (await EventsAsync("?subject=prober")).Should().ContainSingle().Subject;
        (Text(row, "type"), Text(row, "reason"), Text(row, "targetTenantId"), row.GetProperty("count").GetInt32())
            .Should().Be((type, reason, tenant, 1));
    }

    [Theory]
    [InlineData("::ffff:192.0.2.20", "192.0.2.20")]
    [InlineData("2001:DB8:0:0:0:0:0:1", "2001:db8::1")]
    [InlineData("fe80::1%25", "fe80::1")]
    [InlineData("198.51.100.7", "198.51.100.7")]
    [InlineData("12345", null)]
    [InlineData("192.0.2.1 or 1=1", null)]
    [InlineData("gateway.internal", null)]
    public async Task ARejectedValidation_RecordsTheSourceAddressInItsCanonicalForm(
        string sent, string? recorded)
    {
        (await SendAsync(
            HttpMethod.Post, Validate, TestTokenFactory.CreateKeyValidatorToken(),
            new { apiKey = "NOTAKEY", sourceIp = sent, requestedScope = "orders:read", environment = "Production" }))
            .StatusCode.Should().NotBe(HttpStatusCode.InternalServerError);

        var row = (await EventsAsync("?type=API_KEY_REJECTED")).Should().ContainSingle().Subject;
        Text(row, "sourceIp").Should().Be(recorded);
    }

    [Theory]
    [InlineData("PlatformAdmin", true)]
    [InlineData("SecurityAdmin", true)]
    [InlineData("TenantAdmin", false)]
    public async Task PlatformRolesReachingATenant_AreRecorded(string role, bool recorded)
    {
        (await SendAsync(HttpMethod.Get, "/api/v1/tenants/tenant-1/consumers", Token(role, "u")))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var events = await EventsAsync("?type=CROSS_TENANT_ACCESS&tenantId=tenant-1");
        events.Should().HaveCount(recorded ? 1 : 0);
    }

    [Fact]
    public async Task FailedValidations_NameTheKeyOnlyOnceItIsKnown()
    {
        var (tenantId, keyId, apiKey) = await CreateKeyAsync();
        var gateway = TestTokenFactory.CreateKeyValidatorToken();
        Task<HttpResponseMessage> ValidateAsync(object body) => SendAsync(HttpMethod.Post, Validate, gateway, body);

        await ValidateAsync(new { apiKey, sourceIp = "192.0.2.10", requestedScope = "orders:read", environment = "Production" });
        (await EventsAsync("")).Should().BeEmpty("a successful validation is not an event");

        await ValidateAsync(new { apiKey, sourceIp = "192.0.2.10", requestedScope = "other:scope", environment = "Production" });
        await ValidateAsync(new { apiKey = "NOTAKEY", sourceIp = "192.0.2.11", requestedScope = "orders:read", environment = "Production" });
        await ValidateAsync(new
        {
            sourceIp = "192.0.2.12",
            requestedScope = "orders:read",
            environment = "Production",
            signature = new
            {
                method = "GET",
                authority = "api.example.test",
                bodySha256 = Convert.ToBase64String(new byte[32]),
                signatureInput = "nonsense",
                signature = "nonsense",
            },
        });

        var rows = await EventsAsync("");
        var known = rows.Should().ContainSingle(e => Text(e, "sourceIp") == "192.0.2.10").Subject;
        (Text(known, "type"), Text(known, "reason"), Text(known, "keyId"), Text(known, "tenantId"))
            .Should().Be(("API_KEY_REJECTED", "SCOPE_INSUFFICIENT", keyId, tenantId));
        var unknown = rows.Should().ContainSingle(e => Text(e, "sourceIp") == "192.0.2.11").Subject;
        (Text(unknown, "reason"), Text(unknown, "keyId")).Should().Be(("KEY_FORMAT_INVALID", (string?)null));
        var signed = rows.Should().ContainSingle(e => Text(e, "sourceIp") == "192.0.2.12").Subject;
        (Text(signed, "type"), Text(signed, "reason"), Text(signed, "keyId"))
            .Should().Be(("SIGNATURE_REJECTED", "malformed", (string?)null));
        rows.Should().NotContain(e => e.GetRawText().Contains(apiKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AWrongEnvironment_IsStillARejectedKeyEvent()
    {
        var (tenantId, keyId, apiKey) = await CreateKeyAsync();

        await SendAsync(
            HttpMethod.Post, Validate, TestTokenFactory.CreateKeyValidatorToken(),
            new { apiKey, sourceIp = "192.0.2.10", requestedScope = "orders:read", environment = "Sandbox" });

        var row = (await EventsAsync("")).Should().ContainSingle().Subject;
        (Text(row, "type"), Text(row, "reason"), Text(row, "keyId"), Text(row, "tenantId"))
            .Should().Be(("API_KEY_REJECTED", "ENVIRONMENT_MISMATCH", keyId, tenantId));
    }

    [Theory]
    [InlineData("PlatformAdmin")]
    [InlineData("SecurityAdmin")]
    [InlineData("TenantAdmin")]
    [InlineData("Consumer")]
    public async Task ConsoleLogin_IsRecordedForEveryHumanRole(string role)
    {
        (await SendAsync(HttpMethod.Post, Sessions, Token(role, "u")))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var row = (await EventsAsync("?type=CONSOLE_LOGIN_SUCCEEDED")).Should().ContainSingle().Subject;
        (Text(row, "subject"), Text(row, "role"), Text(row, "route")).Should().Be(("u", role, Sessions));
    }

    [Fact]
    public async Task ConsoleLogin_IsNotForMachines()
        => (await SendAsync(HttpMethod.Post, Sessions, TestTokenFactory.CreateKeyValidatorToken()))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

    [Theory]
    [InlineData("state", "login_state")]
    [InlineData("expired", "login_expired")]
    [InlineData("idp", "login_idp")]
    [InlineData("role", "login_role")]
    [InlineData("size", "login_size")]
    [InlineData("rejected", "login_rejected")]
    [InlineData("anything-else", "missing")]
    public async Task ALoginThatFailedWithoutAToken_IsRecordedWithItsCause(string header, string reason)
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Console-Login-Failure", header);

        using var response = await client.PostAsync(Sessions, null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await EventsAsync("?type=TOKEN_REJECTED")).Should().ContainSingle()
            .Which.GetProperty("reason").GetString().Should().Be(reason);
    }

    [Fact]
    public async Task ATokenTheConsoleRefused_IsNotRecordedAsASignIn()
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreateTenantAdminToken("late"));
        client.DefaultRequestHeaders.Add("X-Console-Login-Failure", "rejected");

        using var response = await client.PostAsync(Sessions, null);

        var row = (await EventsAsync("?subject=late")).Should().ContainSingle().Subject;
        (Text(row, "type"), Text(row, "reason")).Should().Be(("TOKEN_REJECTED", "login_rejected"));
    }

    [Theory]
    [InlineData("TenantAdmin")]
    [InlineData("Consumer")]
    [InlineData("System")]
    public async Task TheLog_IsReadByPlatformRolesOnly(string role)
        => (await SendAsync(HttpMethod.Get, Events, Token(role, "u")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

    [Fact]
    public async Task TheLog_IsPagedNewestFirst_AndFiltered()
    {
        for (var i = 0; i < 3; i++)
        {
            Record(new SecurityEvent(SecurityEventTypes.ApiKeyRejected)
            {
                SourceIp = $"192.0.2.{i}",
                Reason = "KEY_NOT_FOUND",
            });
            await FlushAsync();
        }

        using var first = await GetJsonAsync($"{Events}?pageSize=2&type=API_KEY_REJECTED");
        var pagination = first.RootElement.GetProperty("pagination");
        using var second = await GetJsonAsync(
            $"{Events}?pageSize=2&type=API_KEY_REJECTED&cursor={pagination.GetProperty("nextCursor").GetString()}");

        pagination.GetProperty("hasMore").GetBoolean().Should().BeTrue();
        pagination.TryGetProperty("totalCount", out _).Should().BeFalse();
        second.RootElement.GetProperty("pagination").GetProperty("hasMore").GetBoolean().Should().BeFalse();
        new[] { first, second }
            .SelectMany(page => page.RootElement.GetProperty("data").EnumerateArray())
            .Select(e => e.GetProperty("eventId").GetString())
            .Should().OnlyHaveUniqueItems().And.HaveCount(3);
        (await EventsAsync("?sourceIp=192.0.2.1")).Should().ContainSingle();
        (await EventsAsync("?from=2100-01-01T00:00:00Z")).Should().BeEmpty();
        (await EventsAsync("?to=2000-01-01T00:00:00Z")).Should().BeEmpty();
    }

    [Theory]
    [InlineData("?type=NOPE")]
    [InlineData("?pageSize=0")]
    [InlineData("?pageSize=101")]
    [InlineData("?cursor=nope")]
    public async Task AnUnusableQuery_IsRejected(string query)
        => (await SendAsync(HttpMethod.Get, Events + query, TestTokenFactory.CreatePlatformAdminToken()))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

    [Fact]
    public async Task AFloodOfAnonymousEvents_DoesNotHideWhatASignedInUserDid()
    {
        await using var host = fixture.Factory.WithWebHostBuilder(_ => { });
        var recorder = host.Services.GetRequiredService<ISecurityEventRecorder>();
        for (var i = 0; i < 700; i++)
            recorder.Record(new(SecurityEventTypes.RateLimited) { SourceIp = $"source-{i}", Reason = "anonymous" });
        recorder.Record(new(SecurityEventTypes.RateLimited) { Subject = "stolen-account", Reason = "heavy" });

        await using (var flushing = host.Services.CreateAsyncScope())
            await flushing.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();

        Text((await EventsAsync("?subject=stolen-account")).Should().ContainSingle().Subject, "reason")
            .Should().Be("heavy");
    }

    [Fact]
    public async Task VaryingTheSource_FillsAtMost500RowsAMinute_TheRestShareOne()
    {
        // 上限的狀態在行程內、時鐘又是凍結的：用獨立的 host 才不會吃掉別的測試的額度。
        await using var host = fixture.Factory.WithWebHostBuilder(_ => { });
        var recorder = host.Services.GetRequiredService<ISecurityEventRecorder>();
        async Task FlushHostAsync()
        {
            await using var flushing = host.Services.CreateAsyncScope();
            await flushing.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
        }

        for (var i = 0; i < 700; i++)
            recorder.Record(new(SecurityEventTypes.TokenRejected) { SourceIp = $"source-{i}", Reason = "missing" });
        await FlushHostAsync();
        recorder.Record(new(SecurityEventTypes.TokenRejected) { SourceIp = "source-0", Reason = "missing" });
        await FlushHostAsync();

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<AppDbContext>().SecurityEvents
            .AsNoTracking().ToListAsync();

        rows.Should().HaveCount(501);
        rows.Sum(r => r.Count).Should().Be(701);
        var overflow = rows.Should().ContainSingle(r => r.Reason == "overflow").Subject;
        (overflow.Count, overflow.SourceIp).Should().Be((200L, ""));
        rows.Should().ContainSingle(r => r.SourceIp == "source-0").Which.Count.Should().Be(2);
    }

    [Fact]
    public async Task NoiseFromUnknownKeys_DoesNotHideAKnownKey()
    {
        await using var host = fixture.Factory.WithWebHostBuilder(_ => { });
        var recorder = host.Services.GetRequiredService<ISecurityEventRecorder>();
        for (var i = 0; i < 700; i++)
            recorder.Record(new(SecurityEventTypes.ApiKeyRejected) { SourceIp = $"noise-{i}", Reason = "KEY_NOT_FOUND" });
        var keyId = Guid.NewGuid();
        recorder.Record(new(SecurityEventTypes.ApiKeyRejected) { SourceIp = "thief", Reason = "KEY_REVOKED", KeyId = keyId });

        await using (var flushing = host.Services.CreateAsyncScope())
            await flushing.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();

        (await EventsAsync("?sourceIp=thief")).Should().ContainSingle()
            .Which.GetProperty("keyId").GetGuid().Should().Be(keyId);
    }

    [Fact]
    public async Task ABatchThatCannotBeWritten_IsCountedAsDropped()
    {
        await using var host = fixture.Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x"));
        long dropped = 0;
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Name == "apikeymgmt.security_events.dropped")
                    l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => Interlocked.Add(ref dropped, value));
        listener.Start();
        var channel = new SecurityEventChannel(TimeProvider.System, host.Services.GetRequiredService<IMeterFactory>());
        for (var i = 0; i < 3; i++)
            channel.Record(new(SecurityEventTypes.TokenRejected) { SourceIp = "same" });

        await using var scope = host.Services.CreateAsyncScope();
        await new SecurityEventWriter(
            channel, new SecurityEventGroupLimit(), scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            NullLogger<SecurityEventWriter>.Instance).FlushAsync();
        listener.RecordObservableInstruments();

        dropped.Should().Be(3);
    }

    [Fact]
    public async Task OversizedAndUnstorableValues_AreCutInsteadOfLosingTheBatch()
    {
        Record(new SecurityEvent(SecurityEventTypes.TokenRejected)
        {
            SourceIp = new string('1', 5000),
            Route = "a\0b\ud800",
            UserAgent = new string('u', 255) + "\U0001F600",
        });

        var row = (await EventsAsync("")).Should().ContainSingle().Subject;
        Text(row, "sourceIp")!.Length.Should().Be(64);
        Text(row, "userAgent").Should().Be(new string('u', 255));
    }

    [Fact]
    public async Task EventsOlderThanTheRetentionSetting_ArePurged()
    {
        Record(new SecurityEvent(SecurityEventTypes.TokenRejected) { Reason = "missing" });
        await FlushAsync();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
        var retention = scope.ServiceProvider.GetRequiredService<DataRetention>();

        await retention.PurgeAsync();
        (await db.SecurityEvents.CountAsync()).Should().Be(1);

        await db.SecurityEvents.ExecuteUpdateAsync(
            set => set.SetProperty(e => e.FirstSeenAt, now.AddDays(-186)));
        await retention.PurgeAsync();
        (await db.SecurityEvents.CountAsync()).Should().Be(0);
    }

    private static string Token(string role, string sub) => role switch
    {
        "PlatformAdmin" => TestTokenFactory.CreatePlatformAdminToken(sub),
        "SecurityAdmin" => TestTokenFactory.CreateSecurityAdminToken(sub),
        "TenantAdmin" => TestTokenFactory.CreateTenantAdminToken(sub),
        "Consumer" => TestTokenFactory.CreateConsumerToken(sub),
        _ => TestTokenFactory.CreateSystemToken(sub),
    };

    private void Record(SecurityEvent securityEvent)
        => fixture.Factory.Services.GetRequiredService<ISecurityEventRecorder>().Record(securityEvent);

    private async Task FlushAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
    }

    private async Task ClearAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SecurityEvents.ExecuteDeleteAsync();
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string url, string? token, object? body = null)
    {
        using var client = fixture.Factory.CreateClient();
        using var request = new HttpRequestMessage(method, url);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);

        return await client.SendAsync(request);
    }

    // 查詢端點不是租戶路由，本身不會再產生事件。
    private async Task<JsonDocument> GetJsonAsync(string url)
    {
        using var response = await SendAsync(HttpMethod.Get, url, TestTokenFactory.CreatePlatformAdminToken());
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private async Task<List<JsonElement>> EventsAsync(string query)
    {
        await FlushAsync();
        using var body = await GetJsonAsync(Events + query + (query.Length == 0 ? "?" : "&") + "pageSize=100");

        return body.RootElement.GetProperty("data").EnumerateArray().Select(e => e.Clone()).ToList();
    }

    private static string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();

    private async Task<(string TenantId, string KeyId, string ApiKey)> CreateKeyAsync()
    {
        var admin = TestTokenFactory.CreatePlatformAdminToken();
        async Task<JsonElement> PostAsync(string url, object body)
        {
            using var response = await SendAsync(HttpMethod.Post, url, admin, body);
            var text = await response.Content.ReadAsStringAsync();
            response.IsSuccessStatusCode.Should().BeTrue(text);
            using var json = JsonDocument.Parse(text);
            return json.RootElement.Clone();
        }

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!await db.ScopeRegistryEntries.AnyAsync(e => e.ScopeName == "orders:read"))
            {
                db.ScopeRegistryEntries.Add(new("orders:read"));
                await db.SaveChangesAsync();
            }
        }

        var tenantId = (await PostAsync("/api/v1/admin/tenants", new { name = $"sec-{Guid.NewGuid():N}" }))
            .GetProperty("tenantId").GetString()!;
        var consumerId = (await PostAsync($"/api/v1/tenants/{tenantId}/consumers", new { name = "client" }))
            .GetProperty("consumerId").GetString()!;
        var key = await PostAsync(
            $"/api/v1/tenants/{tenantId}/consumers/{consumerId}/keys",
            new
            {
                name = "key",
                environment = "Production",
                scopes = OrderScopes,
                expiresAt = DateTimeOffset.UtcNow.AddDays(1),
            });
        await FlushAsync();
        await ClearAsync();

        return (tenantId, key.GetProperty("keyId").GetString()!, key.GetProperty("rawKey").GetString()!);
    }
}
