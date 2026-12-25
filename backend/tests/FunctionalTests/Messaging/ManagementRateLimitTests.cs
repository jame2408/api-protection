using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.Api.Middleware;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Per-caller limits of the management API (api-spec.md §2.8).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class ManagementRateLimitTests(MessagingFixture fixture) : IAsyncLifetime
{
    private const string Settings = "/api/v1/admin/settings";
    private const string Read = "/api/v1/scopes";
    private const string Heavy = "/api/v1/tenants/tenant-rl/keys/11111111-1111-1111-1111-111111111111/rotate";
    private const string PeerHeader = "X-Test-Peer";
    private const string Sessions = "/api/v1/console/sessions";

    // 允許量是「一分鐘的次數」，迴圈本身花的時間會補回少許。
    private const int Slack = 5;

    public async Task InitializeAsync() => await ResetAsync();

    public async Task DisposeAsync() => await ResetAsync();

    [Fact]
    public async Task EachSignedInCaller_HasTheirOwnAllowance()
    {
        await using var host = Host(new FakeSettings(management: 60));
        using var client = host.CreateClient();
        var first = TestTokenFactory.CreatePlatformAdminToken(sub: "rl-first");

        var statuses = await SendManyAsync(client, 60 + Slack, Read, first);

        statuses.Take(60).Should().AllBeEquivalentTo(HttpStatusCode.OK);
        statuses.Should().Contain(HttpStatusCode.TooManyRequests);
        (await SendAsync(client, Read, TestTokenFactory.CreatePlatformAdminToken(sub: "rl-second")))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task TheSameUser_IsCountedOnceHoweverTheyConnect()
    {
        await using var host = Host(new FakeSettings(management: 60));
        using var client = host.CreateClient();
        var token = TestTokenFactory.CreatePlatformAdminToken(sub: "rl-roaming");

        await SendManyAsync(client, 60, Read, token, peer: "192.0.2.1");
        var elsewhere = await SendManyAsync(client, Slack, Read, token, peer: "192.0.2.2");

        elsewhere.Should().Contain(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task SigningOut_StillWorks_WhenTheGeneralAllowanceIsUsedUp()
    {
        await using var host = Host(new FakeSettings(management: 60));
        using var client = host.CreateClient();
        var token = TestTokenFactory.CreatePlatformAdminToken(sub: "rl-drained", name: Guid.NewGuid().ToString());
        (await SendManyAsync(client, 60 + Slack, Read, token)).Should().Contain(HttpStatusCode.TooManyRequests);

        using var response = await SendAsync(client, Sessions, token, HttpMethod.Delete);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    // 每個權杖一份：拿著已登出副本的人用不掉本人下一次登入的額度，也不佔一般額度。
    [Fact]
    public async Task SigningOut_IsLimitedPerToken()
    {
        await using var host = Host(new FakeSettings(management: 60));
        using var client = host.CreateClient();
        static string Token() => TestTokenFactory.CreatePlatformAdminToken(
            sub: "rl-leaving", name: Guid.NewGuid().ToString());
        async Task<HttpStatusCode> SignOutAsync(string token)
        {
            using var response = await SendAsync(client, Sessions, token, HttpMethod.Delete);
            return response.StatusCode;
        }

        var copied = Token();
        var statuses = new List<HttpStatusCode>();
        // 簽章後補「=」仍是同一個權杖，換寫法不會多拿一份。
        for (var i = 0; i < 60 + Slack; i++)
            statuses.Add(await SignOutAsync(i % 2 == 0 ? copied : copied + "="));

        statuses[0].Should().Be(HttpStatusCode.NoContent);
        statuses.Skip(1).Take(59).Should().AllBeEquivalentTo(HttpStatusCode.Unauthorized);
        statuses.Should().Contain(HttpStatusCode.TooManyRequests);
        (await SignOutAsync(Token())).Should().Be(HttpStatusCode.NoContent);
        (await SendManyAsync(client, 60, Read, Token())).Should().AllBeEquivalentTo(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ALimitedRequest_DoesNotLookTheTokenUp()
    {
        var lookups = new ConsoleLogoutTests.Lookups();
        await using var limited = Host(new FakeSettings(management: 60));
        await using var host = lookups.On(limited);
        using var client = host.CreateClient();
        var token = TestTokenFactory.CreatePlatformAdminToken(sub: "rl-lookups");

        var statuses = await SendManyAsync(client, 90, Read, token);

        lookups.Count.Should().Be(statuses.Count(status => status != HttpStatusCode.TooManyRequests))
            .And.BeLessThan(90);
    }

    [Fact]
    public async Task HeavyOperations_HaveASmallerAllowance_AndLeaveReadsAlone()
    {
        await using var host = Host(new FakeSettings(management: 60, heavy: 5));
        using var client = host.CreateClient();
        var token = TestTokenFactory.CreatePlatformAdminToken(sub: "rl-heavy");

        var statuses = await SendManyAsync(client, 40, Heavy, token, HttpMethod.Post);

        statuses.Take(5).Should().NotContain(HttpStatusCode.TooManyRequests);
        statuses.Skip(5).Should().OnlyContain(status => status == HttpStatusCode.TooManyRequests);
        // 被擋下的重操作不佔一般額度。
        (await SendManyAsync(client, 50, Read, token)).Should().AllBeEquivalentTo(HttpStatusCode.OK);
    }

    [Fact]
    public async Task HeavyOperations_AlsoCountTowardsTheGeneralAllowance()
    {
        await using var host = Host(new FakeSettings(management: 60, heavy: 1000));
        using var client = host.CreateClient();
        var token = TestTokenFactory.CreatePlatformAdminToken(sub: "rl-both");

        await SendManyAsync(client, 60, Heavy, token, HttpMethod.Post);

        (await SendManyAsync(client, Slack, Read, token)).Should().Contain(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task ARefusal_IsTheOrdinaryEnvelope_WithRetryAfter()
    {
        await using var host = Host(new FakeSettings(anonymous: 10));
        using var client = host.CreateClient();
        await SendManyAsync(client, 10, Read, token: null);

        using var response = await SendAsync(client, Read, token: null);

        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("errorCode").GetString().Should().Be("RATE_LIMITED");
        response.Headers.RetryAfter!.Delta!.Value.TotalSeconds.Should().BeInRange(1, 6);
        response.Headers.Contains("X-Correlation-Id").Should().BeTrue();
    }

    [Theory]
    [InlineData("anonymous")]
    [InlineData("user")]
    [InlineData("heavy")]
    public async Task AnExhaustedAllowance_ComesBackAfterTheAdvertisedWait(string kind)
    {
        // 每分鐘 120 次＝每半秒補一次。
        await using var host = Host(new FakeSettings(
            management: kind == "user" ? 120 : 10000, heavy: kind == "heavy" ? 120 : 1000,
            anonymous: kind == "anonymous" ? 120 : 10000));
        using var client = host.CreateClient();
        var token = kind == "anonymous" ? null : TestTokenFactory.CreatePlatformAdminToken(sub: "rl-back-" + kind);
        var (url, method) = kind == "heavy" ? (Heavy, HttpMethod.Post) : (Read, HttpMethod.Get);
        var refused = await UntilRefusedAsync(client, url, token, method);

        await Task.Delay(refused + TimeSpan.FromMilliseconds(100));

        using var response = await SendAsync(client, url, token, method);
        response.StatusCode.Should().NotBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task UnusableTokens_AreCountedByAddress_NotAgainstTheUserTheyName()
    {
        await using var host = Host(new FakeSettings(management: 60, anonymous: 10));
        using var client = host.CreateClient();
        var forged = TestTokenFactory.CreateTokenSignedWithAnotherKey();

        var statuses = await SendManyAsync(client, 80, Read, forged);

        statuses.Take(10).Should().AllBeEquivalentTo(HttpStatusCode.Unauthorized);
        statuses.Should().Contain(HttpStatusCode.TooManyRequests);
        (await SendManyAsync(client, 60, Read, TestTokenFactory.CreateSecurityAdminToken()))
            .Should().AllBeEquivalentTo(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff:ffff:ffff:fffe", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    [InlineData("192.0.2.7", "::ffff:192.0.2.7", true)]
    [InlineData("192.0.2.7", "192.0.2.8", false)]
    public async Task AnonymousCallers_AreGroupedByAddress_AndByTheSlash64ForIpv6(
        string first, string second, bool shared)
    {
        await using var host = Host(new FakeSettings(anonymous: 10));
        using var client = host.CreateClient();
        await SendManyAsync(client, 10, Read, token: null, peer: first);

        using var response = await SendAsync(client, Read, token: null, peer: second);

        response.StatusCode.Should().Be(shared ? HttpStatusCode.TooManyRequests : HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("GET", "/no/such/path", HttpStatusCode.NotFound)]
    [InlineData("DELETE", "/api/v1/scopes", HttpStatusCode.MethodNotAllowed)]
    [InlineData("GET", "/API/V1/SCOPES/", HttpStatusCode.Unauthorized)]
    public async Task RequestsThatReachNoEndpoint_AreCountedToo(string method, string url, HttpStatusCode before)
    {
        await using var host = Host(new FakeSettings(anonymous: 10));
        using var client = host.CreateClient();

        var statuses = await SendManyAsync(client, 10 + Slack, url, token: null, new HttpMethod(method));

        statuses.Take(10).Should().AllBeEquivalentTo(before);
        statuses.Should().Contain(HttpStatusCode.TooManyRequests);
    }

    [Theory]
    [InlineData("GET", "/health/live")]
    [InlineData("GET", "/health/ready")]
    [InlineData("POST", "/api/internal/v1/validate-key")]
    [InlineData("POST", "/API/INTERNAL/V1/VALIDATE-KEY/")]
    [InlineData("POST", "/internal/security/leaked-keys")]
    [InlineData("POST", "/internal/keys/11111111-1111-1111-1111-111111111111/lock")]
    public async Task InternalEndpointsAndHealthChecks_AreNeverLimited(string method, string url)
    {
        await using var host = Host(new FakeSettings(anonymous: 10));
        using var client = host.CreateClient();

        var statuses = await SendManyAsync(client, 30, url, token: null, new HttpMethod(method));

        statuses.Should().NotContain(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public void TheCostlyAndTheExemptEndpoints_AreExactlyThese()
    {
        var endpoints = Endpoints();

        Of(RateLimitClass.Heavy).Should().BeEquivalentTo(
            "POST /api/v1/tenants/{tenantId}/consumers/{consumerId}/keys",
            "POST /api/v1/tenants/{tenantId}/keys/{keyId}/rotate",
            "POST /api/v1/tenants/{tenantId}/audit-logs/export",
            "GET /api/v1/tenants/{tenantId}/audit-logs/exports/{exportId}",
            "POST /api/v1/tenants/{tenantId}/consumers",
            "POST /api/v1/tenants/{tenantId}/teams",
            "POST /api/v1/tenants/{tenantId}/teams/{teamId:guid}/scopes",
            "POST /api/v1/tenants/{tenantId}/teams/{teamId:guid}/access-requests",
            "POST /api/v1/admin/users/sign-out");
        Of(RateLimitClass.SignOut).Should().Equal("DELETE /api/v1/console/sessions");
        Of(RateLimitClass.Exempt).Should().BeEquivalentTo(
            "GET /health/live",
            "GET /health/ready",
            "POST /api/internal/v1/validate-key",
            "POST /internal/security/leaked-keys",
            "POST /internal/keys/{keyId}/lock");

        IEnumerable<string> Of(RateLimitClass wanted) => endpoints
            .Where(e => e.Metadata.GetMetadata<RateLimitMetadata>()?.Class == wanted)
            .Select(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods[0] ?? "GET")
                         + " " + e.RoutePattern.RawText);
    }

    // 新加的內部端點忘了列入清單，系統帳號就會被限速。
    [Fact]
    public void EveryInternalOrMachineEndpoint_IsExempt()
    {
        string[] machines = [MachineRoles.KeyValidator, MachineRoles.LeakReporter, MachineRoles.KeyLocker];
        var internals = Endpoints()
            .Where(e => e.RoutePattern.RawText!.TrimStart('/').Split('/').Contains("internal")
                        || e.RoutePattern.RawText!.StartsWith("/health", StringComparison.Ordinal)
                        || e.Metadata.GetOrderedMetadata<AuthorizationPolicy>()
                            .SelectMany(p => p.Requirements)
                            .OfType<RolesAuthorizationRequirement>()
                            .Any(r => r.AllowedRoles.Intersect(machines).Any()))
            .ToList();

        internals.Should().HaveCountGreaterThanOrEqualTo(5);
        internals.Should().OnlyContain(
            e => e.Metadata.GetMetadata<RateLimitMetadata>() != null
                 && e.Metadata.GetMetadata<RateLimitMetadata>()!.Class == RateLimitClass.Exempt);
    }

    private RouteEndpoint[] Endpoints()
        => fixture.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .ToArray();

    [Fact]
    public async Task ASavedSetting_TakesEffectWithoutARestart()
    {
        var clock = new SteppingClock();
        await using var host = Host(settings: null, clock);
        using var client = host.CreateClient();
        var admin = TestTokenFactory.CreatePlatformAdminToken(sub: "rl-settings");
        await SendManyAsync(client, 1, Read, token: null, peer: "192.0.2.20");

        using var saved = await SendAsync(client, Settings, admin, HttpMethod.Put, body: new
        {
            maxGracePeriodDays = 7,
            suspendedTenantBlocksKeys = true,
            securityEventRetentionDays = 90,
            auditRetentionDays = 1095,
            managementRequestsPerMinute = 300,
            heavyOperationsPerMinute = 30,
            anonymousRequestsPerMinute = 10,
            maxKeyValidityDaysProduction = 365,
            maxKeyValidityDaysSandbox = 365,
            keyExpiryNoticeDays = 30,
            unusedKeyNoticeDays = 90,
            suspendUnusedKeys = false,
            version = "0",
        });
        saved.StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendManyAsync(client, 20, Read, token: null, peer: "192.0.2.21"))
            .Should().NotContain(HttpStatusCode.TooManyRequests, "the replica still holds the old value");

        clock.Advance(TimeSpan.FromSeconds(11));
        var statuses = await SendManyAsync(client, 20, Read, token: null, peer: "192.0.2.22");

        statuses.Take(10).Should().AllBeEquivalentTo(HttpStatusCode.Unauthorized);
        statuses.Should().Contain(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Settings_AreReadOnceInAWhile_NotPerRequest()
    {
        var clock = new SteppingClock();
        var settings = new FakeSettings();
        await using var host = Host(settings, clock);
        using var client = host.CreateClient();

        await SendManyAsync(client, 30, "/nowhere", token: null);
        settings.Reads.Should().Be(1);

        clock.Advance(TimeSpan.FromSeconds(11));
        await SendManyAsync(client, 30, "/nowhere", token: null);
        settings.Reads.Should().Be(2);
    }

    [Fact]
    public async Task WhenTheSettingsCannotBeRead_TheLastOnesStayInForce()
    {
        var clock = new SteppingClock();
        var settings = new FakeSettings(anonymous: 10);
        await using var host = Host(settings, clock);
        using var client = host.CreateClient();
        await SendManyAsync(client, 1, Read, token: null, peer: "192.0.2.30");

        settings.Fails = true;
        clock.Advance(TimeSpan.FromSeconds(11));
        var statuses = await SendManyAsync(client, 10 + Slack, Read, token: null, peer: "192.0.2.31");

        settings.Reads.Should().Be(2);
        statuses.Take(10).Should().AllBeEquivalentTo(HttpStatusCode.Unauthorized);
        statuses.Should().Contain(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task ValuesNobodyCouldHaveSaved_FallBackToTheDefaults()
    {
        var settings = new ManagementRateLimitSettings(TimeProvider.System, NullLogger<ManagementRateLimitSettings>.Instance);
        await using var services = new ServiceCollection()
            .AddSingleton<IPlatformSettingsReader>(new FakeSettings(management: 0)).BuildServiceProvider();

        (await settings.CurrentAsync(services)).ManagementRequestsPerMinute.Should().Be(300);
    }

    [Fact]
    public async Task WhenTheSettingsWereNeverRead_TheDefaultsApply()
    {
        await using var host = Host(new FakeSettings(anonymous: 10) { Fails = true });
        using var client = host.CreateClient();

        var statuses = await SendManyAsync(client, 60 + Slack, Read, token: null);

        statuses.Take(60).Should().AllBeEquivalentTo(HttpStatusCode.Unauthorized);
        statuses.Should().Contain(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task ConcurrentRequests_DoNotExceedTheAllowance()
    {
        await using var host = Host(new FakeSettings(anonymous: 10));
        using var client = host.CreateClient();
        await SendManyAsync(client, 1, Read, token: null, peer: "192.0.2.40");

        var responses = await Task.WhenAll(Enumerable.Range(0, 100)
            .Select(_ => SendAsync(client, Read, token: null, peer: "192.0.2.41")));

        responses.Count(r => r.StatusCode != HttpStatusCode.TooManyRequests).Should().BeInRange(10, 11);
    }

    [Fact]
    public async Task TurnedOff_NothingIsLimited()
    {
        using var client = fixture.Factory.CreateClient();

        var statuses = await SendManyAsync(client, 100, Read, token: null);

        statuses.Should().NotContain(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Refusals_AreRecordedAsSecurityEvents_WithOnlyVerifiedIdentities()
    {
        await using var host = Host(new FakeSettings(management: 60, heavy: 5, anonymous: 10));
        using var client = host.CreateClient();
        await ClearEventsAsync();
        var token = TestTokenFactory.CreatePlatformAdminToken(sub: "rl-event");

        await SendManyAsync(client, 6, Heavy, token, HttpMethod.Post, "192.0.2.50");
        await SendManyAsync(client, 60, Read, token, peer: "192.0.2.50");
        await SendManyAsync(client, 11, Read, TestTokenFactory.CreateTokenSignedWithAnotherKey(), peer: "192.0.2.51");

        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
        var events = await scope.ServiceProvider.GetRequiredService<AppDbContext>().SecurityEvents
            .AsNoTracking().ToListAsync();
        var limited = events.Where(e => e.Type == "RATE_LIMITED").ToList();
        limited.Select(e => (e.Reason, e.Subject, e.SourceIp, e.Route)).Should().Contain(
            ("heavy", "rl-event", "192.0.2.50", "/api/v1/tenants/{tenantId}/keys/{keyId}/rotate"))
            .And.Contain(("anonymous", "", "192.0.2.51", Read));
        limited.Should().Contain(e => e.Reason == "user" && e.Subject == "rl-event");
        events.Where(e => e.Type == "TOKEN_REJECTED").Sum(e => e.Count).Should().Be(11);

        using var response = await SendAsync(
            client, "/api/v1/admin/security-events?type=RATE_LIMITED",
            TestTokenFactory.CreateSecurityAdminToken(sub: "rl-reader"));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // TOKEN_FORGERY 的預設門檻是 5 分鐘 20 次（api-spec.md §3.9.1）：在匿名額度內也要能達到。
    [Fact]
    public async Task ByDefault_ForgedTokensStillReachTheForgeryThreshold()
    {
        await using var host = Host(new FakeSettings());
        using var client = host.CreateClient();
        await ClearEventsAsync();

        var statuses = await SendManyAsync(
            client, 20, Read, TestTokenFactory.CreateTokenSignedWithAnotherKey(), peer: "192.0.2.60");

        statuses.Should().AllBeEquivalentTo(HttpStatusCode.Unauthorized);
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
        var events = await scope.ServiceProvider.GetRequiredService<AppDbContext>().SecurityEvents
            .AsNoTracking().ToListAsync();
        events.Where(e => e.Type == "TOKEN_REJECTED" && e.Reason == "invalid_signature")
            .Sum(e => e.Count).Should().Be(20);
    }

    // 有效的權杖不看來源額度，429 因此仍能分辨真假：先用垃圾請求打空額度，不能讓偽造的嘗試沒有紀錄。
    [Fact]
    public async Task ForgedTokens_AreStillRecorded_OnceTheSourceIsLimited()
    {
        await using var host = Host(new FakeSettings(anonymous: 10));
        using var client = host.CreateClient();
        await ClearEventsAsync();
        await SendManyAsync(client, 30, "/api/v1/no-such-path", token: null, peer: "192.0.2.61");

        var statuses = await SendManyAsync(
            client, 25, Read, TestTokenFactory.CreateTokenSignedWithAnotherKey(), peer: "192.0.2.61");

        statuses.Should().Contain(HttpStatusCode.TooManyRequests);
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
        var events = await scope.ServiceProvider.GetRequiredService<AppDbContext>().SecurityEvents
            .AsNoTracking().ToListAsync();
        events.Where(e => e.Type == "TOKEN_REJECTED" && e.Reason == "invalid_signature" && e.SourceIp == "192.0.2.61")
            .Sum(e => e.Count).Should().Be(25);
    }

    [Fact]
    public async Task RefusalsAreCounted_ByKind_FromZero()
    {
        await using var host = Host(new FakeSettings(anonymous: 10));
        using var client = host.CreateClient();
        var meters = host.Services.GetRequiredService<IMeterFactory>();
        var values = new Dictionary<string, long>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Name == "apikeymgmt.management.rate_limited" && instrument.Meter.Scope == meters)
                    l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
            values[string.Join(",", tags.ToArray().Select(t => $"{t.Key}={t.Value}"))] = value);
        listener.Start();

        listener.RecordObservableInstruments();
        values.Should().BeEquivalentTo(new Dictionary<string, long>
        {
            ["kind=user"] = 0,
            ["kind=heavy"] = 0,
            ["kind=anonymous"] = 0,
        });

        await SendManyAsync(client, 13, Read, token: null);
        listener.RecordObservableInstruments();

        values["kind=anonymous"].Should().BeInRange(2, 3);
        values["kind=user"].Should().Be(0);
    }

    [Theory]
    [InlineData("signed out")]
    [InlineData("forced")]
    public async Task ARefusedToken_DoesNotUseUpItsOwnersAllowance(string how)
    {
        await using var host = Host(new FakeSettings(management: 60, heavy: 5, anonymous: 10));
        using var client = host.CreateClient();
        var user = $"rl-refused-{Guid.NewGuid():N}";
        var stolen = TestTokenFactory.CreatePlatformAdminToken(sub: user, name: "stolen");
        var other = TestTokenFactory.CreatePlatformAdminToken(sub: user + "-other");
        DateTimeOffset revokedBefore = default;
        if (how == "signed out")
        {
            using var logout = await SendAsync(client, Sessions, stolen, HttpMethod.Delete);
            logout.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
        else
        {
            using var forced = await SendAsync(
                client, "/api/v1/admin/users/sign-out",
                TestTokenFactory.CreateSecurityAdminToken(sub: user + "-admin"), HttpMethod.Post,
                body: new { subject = user, reason = "stolen" });
            forced.StatusCode.Should().Be(HttpStatusCode.OK);
            using var body = JsonDocument.Parse(await forced.Content.ReadAsStringAsync());
            revokedBefore = body.RootElement.GetProperty("revokedBefore").GetDateTimeOffset();
        }

        var flood = await SendManyAsync(client, 100, Heavy, stolen, HttpMethod.Post, "192.0.2.70");
        flood.AddRange(await SendManyAsync(client, 100, Read, stolen, peer: "192.0.2.70"));
        var logouts = await SendManyAsync(client, 30, Sessions, stolen, HttpMethod.Delete, "192.0.2.70");

        flood.Concat(logouts).Should().OnlyContain(
            s => s == HttpStatusCode.Unauthorized || s == HttpStatusCode.TooManyRequests);
        flood.Should().Contain(HttpStatusCode.TooManyRequests, "the source has an allowance of its own");
        // 第一次拒絕查過資料庫才知道，那一次扣本人的；之後的都扣來源的。
        var fresh = how == "signed out"
            ? TestTokenFactory.CreatePlatformAdminToken(sub: user, name: "fresh")
            : TestTokenFactory.CreateTokenIssuedAt(revokedBefore.AddSeconds(62), user);
        (await SendManyAsync(client, 4, Heavy, fresh, HttpMethod.Post))
            .Should().NotContain([HttpStatusCode.TooManyRequests, HttpStatusCode.Unauthorized]);
        (await SendManyAsync(client, 50, Read, fresh)).Should().AllBeEquivalentTo(HttpStatusCode.OK);
        (await SendAsync(client, Read, other, peer: "192.0.2.70")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private WebApplicationFactory<Program> Host(FakeSettings? settings, TimeProvider? clock = null)
        => fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ManagementRateLimit:Enabled", "true");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IStartupFilter>(new PeerFromHeader());
                if (settings is not null)
                    services.AddScoped<IPlatformSettingsReader>(_ => settings);
                if (clock is not null)
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton(clock);
                }
            });
        });

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, string url, string? token, HttpMethod? method = null, string? peer = null,
        object? body = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, url);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (peer is not null)
            request.Headers.Add(PeerHeader, peer);
        if (request.Method != HttpMethod.Get)
            request.Content = JsonContent.Create(body ?? new { });

        return await client.SendAsync(request);
    }

    private static async Task<List<HttpStatusCode>> SendManyAsync(
        HttpClient client, int count, string url, string? token, HttpMethod? method = null, string? peer = null)
    {
        var statuses = new List<HttpStatusCode>(count);
        for (var i = 0; i < count; i++)
        {
            using var response = await SendAsync(client, url, token, method, peer);
            statuses.Add(response.StatusCode);
        }

        return statuses;
    }

    /// <returns>The advertised wait.</returns>
    private static async Task<TimeSpan> UntilRefusedAsync(
        HttpClient client, string url, string? token, HttpMethod method)
    {
        var started = Stopwatch.StartNew();
        while (started.Elapsed < TimeSpan.FromSeconds(30))
        {
            using var response = await SendAsync(client, url, token, method);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return response.Headers.RetryAfter!.Delta!.Value;
        }

        throw new TimeoutException("The allowance never ran out.");
    }

    // 單列設定是整個測試資料庫共用的。
    private async Task ResetAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Database.ExecuteSqlRawAsync("""DELETE FROM "PlatformSettings" """);
    }

    private async Task ClearEventsAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Database.ExecuteSqlRawAsync("""DELETE FROM "SecurityEvents" """);
    }

    private sealed class FakeSettings(int management = 300, int heavy = 30, int anonymous = 60)
        : IPlatformSettingsReader
    {
        private int _reads;

        public int Reads => _reads;

        public bool Fails { get; set; }

        public Task<PlatformSettingsSnapshot> ReadAsync(CancellationToken cancel = default)
        {
            Interlocked.Increment(ref _reads);

            return Fails
                ? Task.FromException<PlatformSettingsSnapshot>(new TimeoutException("settings unavailable"))
                : Task.FromResult(PlatformSettings.Defaults with
                {
                    ManagementRequestsPerMinute = management,
                    HeavyOperationsPerMinute = heavy,
                    AnonymousRequestsPerMinute = anonymous,
                });
        }
    }

    private sealed class SteppingClock : TimeProvider
    {
        private long _offset;

        public override long GetTimestamp() => base.GetTimestamp() + Interlocked.Read(ref _offset);

        public void Advance(TimeSpan by)
            => Interlocked.Add(ref _offset, (long)(by.TotalSeconds * TimestampFrequency));
    }

    /// <summary>TestServer has no connection; the test names the socket peer itself.</summary>
    private sealed class PeerFromHeader : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                if (IPAddress.TryParse(context.Request.Headers[PeerHeader].ToString(), out var address))
                    context.Connection.RemoteIpAddress = address;

                return following(context);
            });
            next(app);
        };
    }
}
