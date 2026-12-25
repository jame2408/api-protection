using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Persistence.Repositories;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.Monitoring.EvaluateSecurityAlerts;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Signing out makes the token unusable at once (api-spec.md §3.8.3).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed partial class ConsoleLogoutTests(MessagingFixture fixture)
{
    private const string Sessions = "/api/v1/console/sessions";
    private const string Read = "/api/v1/scopes";

    private static readonly string[] HumanRoles = ["PlatformAdmin", "SecurityAdmin", "TenantAdmin", "Consumer"];

    // 同一秒內 claim 相同的權杖是同一份文字；每個測試都要自己的。
    private static string Token(string sub = "logout-user")
        => TestTokenFactory.CreatePlatformAdminToken(sub, name: Guid.NewGuid().ToString());

    [Fact]
    public async Task AfterLogout_EveryEndpointPeopleMayCall_RefusesTheToken()
    {
        using var client = fixture.Factory.CreateClient();
        var token = Token();
        var endpoints = fixture.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetOrderedMetadata<AuthorizationPolicy>()
                .SelectMany(p => p.Requirements)
                .OfType<RolesAuthorizationRequirement>()
                .Any(r => r.AllowedRoles.Intersect(HumanRoles).Any()))
            .Select(e => (Method: e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods[0],
                Url: Parameter().Replace(e.RoutePattern.RawText!, "11111111-1111-1111-1111-111111111111")))
            .ToList();

        await LogoutAsync(client, token);

        endpoints.Should().HaveCountGreaterThan(40).And.Contain(("POST", Sessions)).And.Contain(("DELETE", Sessions));
        foreach (var (method, url) in endpoints)
        {
            using var response = await SendAsync(client, new HttpMethod(method), url, token);
            await ShouldBeRevokedAsync(response, $"{method} {url}");
        }
    }

    [Fact]
    public async Task AnotherTokenOfTheSameUser_IsUntouched()
    {
        using var client = fixture.Factory.CreateClient();
        var other = Token();

        await LogoutAsync(client, Token());

        (await StatusAsync(client, other)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AnotherReplica_RefusesTheTokenAtOnce()
    {
        await using var first = fixture.Factory.WithWebHostBuilder(_ => { });
        await using var second = fixture.Factory.WithWebHostBuilder(_ => { });
        using var here = first.CreateClient();
        using var there = second.CreateClient();
        var token = Token();
        // 先讓另一個副本看過它：若有快取，這裡就會留下「有效」。
        (await StatusAsync(there, token)).Should().Be(HttpStatusCode.OK);

        await LogoutAsync(here, token);

        using var response = await SendAsync(there, HttpMethod.Get, Read, token);
        await ShouldBeRevokedAsync(response);
    }

    [Fact]
    public async Task WithAnIdentityProvider_LogoutWorksTheSame()
    {
        await using var idp = await FakeIdentityProvider.StartAsync();
        await using var host = OidcHost(idp);
        using var client = host.CreateClient();
        var token = idp.Sign(idp.Claims());
        (await StatusAsync(client, token)).Should().Be(HttpStatusCode.OK);

        await LogoutAsync(client, token);

        using var response = await SendAsync(client, HttpMethod.Get, Read, token);
        await ShouldBeRevokedAsync(response);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RewritingTheSignatureText_DoesNotBringTheTokenBack(bool oidc)
    {
        await using var idp = await FakeIdentityProvider.StartAsync();
        await using var host = oidc ? OidcHost(idp) : fixture.Factory.WithWebHostBuilder(_ => { });
        using var client = host.CreateClient();
        var token = oidc ? idp.Sign(idp.Claims()) : Token();
        var accepted = new List<string>();
        foreach (var variant in SignatureSpellings(token))
        {
            if (await StatusAsync(client, variant) == HttpStatusCode.OK)
                accepted.Add(variant);
        }

        await LogoutAsync(client, token);

        accepted.Should().NotBeEmpty("otherwise this proves nothing about the revocation list");
        foreach (var variant in accepted)
        {
            using var response = await SendAsync(client, HttpMethod.Get, Read, variant);
            await ShouldBeRevokedAsync(response, variant[(variant.LastIndexOf('.') + 1)..]);
        }
    }

    [Fact]
    public async Task RepeatedAndConcurrentLogouts_NeverFail()
    {
        using var client = fixture.Factory.CreateClient();
        var token = Token();

        var responses = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => SendAsync(client, HttpMethod.Delete, Sessions, token)));

        var statuses = responses.Select(r => r.StatusCode).ToList();
        statuses.Should().Contain(HttpStatusCode.NoContent)
            .And.OnlyContain(s => s == HttpStatusCode.NoContent || s == HttpStatusCode.Unauthorized);
        using var again = await SendAsync(client, HttpMethod.Delete, Sessions, token);
        await ShouldBeRevokedAsync(again);
    }

    [Theory]
    [InlineData("KeyValidator")]
    [InlineData("LeakReporter")]
    [InlineData("KeyLocker")]
    [InlineData("System")]
    public async Task MachinesCannotSignOut(string role)
    {
        using var client = fixture.Factory.CreateClient();
        var token = role switch
        {
            "KeyValidator" => TestTokenFactory.CreateKeyValidatorToken(),
            "LeakReporter" => TestTokenFactory.CreateLeakReporterToken(),
            "KeyLocker" => TestTokenFactory.CreateKeyLockerToken(),
            _ => TestTokenFactory.CreateSystemToken(),
        };

        using var response = await SendAsync(client, HttpMethod.Delete, Sessions, token);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // 對稱金鑰模式不限制角色數：混有系統角色的權杖登出後，也不能再打只給系統帳號的端點。
    [Theory]
    [InlineData("LeakReporter", "/internal/security/leaked-keys")]
    [InlineData("KeyLocker", "/internal/keys/11111111-1111-1111-1111-111111111111/lock")]
    [InlineData("KeyValidator", "/api/internal/v1/validate-key")]
    public async Task ATokenThatIsAlsoAMachines_IsRefusedThereToo(string machineRole, string url)
    {
        using var client = fixture.Factory.CreateClient();
        var token = TestTokenFactory.CreateMixedRoleToken(machineRole);
        using (var before = await SendAsync(client, HttpMethod.Post, url, token))
            before.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized).And.NotBe(HttpStatusCode.Forbidden);

        await LogoutAsync(client, token);

        using var response = await SendAsync(client, HttpMethod.Post, url, token);
        await ShouldBeRevokedAsync(response);
    }

    [Fact]
    public async Task LogoutAndLaterUse_AreRecorded_WithoutRaisingTheForgeryAlert()
    {
        using var client = fixture.Factory.CreateClient();
        await ClearSecurityAsync();
        var token = Token("signed-out-user");
        await LogoutAsync(client, token);

        for (var i = 0; i < 30; i++)
            (await StatusAsync(client, token)).Should().Be(HttpStatusCode.Unauthorized);

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var events = await db.SecurityEvents.AsNoTracking().ToListAsync();
        events.GroupBy(e => (e.Type, e.Reason, e.Subject, e.Role, e.Method, e.Route))
            .Select(g => (g.Key, g.Sum(e => e.Count)))
            .Should().BeEquivalentTo(
            [
                (("CONSOLE_LOGOUT", "", "signed-out-user", "PlatformAdmin", "DELETE", Sessions), 1),
                (("TOKEN_REJECTED", "revoked", "signed-out-user", "PlatformAdmin", "GET", Read), 30),
            ]);
        (await scope.ServiceProvider.GetRequiredService<IEvaluateSecurityAlertsHandler>().HandleAsync())
            .IsSuccess.Should().BeTrue();
        (await db.SecurityEventAlerts.Select(a => new { a.Type, a.Target }).ToListAsync())
            .Should().Equal(new { Type = "REVOKED_TOKEN_USED", Target = "signed-out-user" });

        using var listed = await SendAsync(
            client, HttpMethod.Get, "/api/v1/admin/security-events?type=CONSOLE_LOGOUT",
            TestTokenFactory.CreateSecurityAdminToken());
        listed.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OnlyRequestsOfPeople_ToEndpointsThatExist_LookTheTokenUp()
    {
        var lookups = new Lookups();
        await using var host = lookups.On(fixture.Factory);
        using var client = host.CreateClient();
        var person = Token();

        foreach (var url in new[]
                 {
                     "/api/internal/v1/validate-key", "/internal/security/leaked-keys",
                     "/internal/keys/11111111-1111-1111-1111-111111111111/lock",
                 })
        {
            (await SendAsync(client, HttpMethod.Post, url, TestTokenFactory.CreateTokenFor(url))).Dispose();
            (await SendAsync(client, HttpMethod.Post, url, person)).Dispose();
        }

        (await StatusAsync(client, TestTokenFactory.CreateKeyValidatorToken()))
            .Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(client, HttpMethod.Get, "/health/live", person)).Dispose();
        (await SendAsync(client, HttpMethod.Get, "/api/v1/no-such-path", person)).Dispose();
        (await SendAsync(client, HttpMethod.Put, Read, person)).Dispose();
        (await client.GetAsync(Read)).Dispose();
        lookups.Count.Should().Be(0);

        // 不快取：每個請求查一次。
        await StatusAsync(client, person);
        await StatusAsync(client, person);
        lookups.Count.Should().Be(2);
    }

    [Theory]
    [InlineData("GET", Read)]
    [InlineData("POST", Sessions)]
    [InlineData("DELETE", Sessions)]
    public async Task WhenTheListCannotBeRead_NothingGetsThrough(string method, string url)
    {
        var lookups = new Lookups { Fails = true };
        await using var host = lookups.On(fixture.Factory);
        using var client = host.CreateClient();

        using var response = await SendAsync(client, new HttpMethod(method), url, Token());

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    // 清掉一筆仍可能被接受的權杖，等於讓它復活。
    [Fact]
    public async Task TheRecord_OutlivesEveryMomentTheTokenIsAcceptable()
    {
        await using var idp = await FakeIdentityProvider.StartAsync();
        await using var host = OidcHost(idp);
        using var client = host.CreateClient();
        var expiry = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(-4).ToUnixTimeSeconds());
        var claims = idp.Claims();
        claims["exp"] = expiry.ToUnixTimeSeconds();
        var token = idp.Sign(claims);
        foreach (var mode in new[] { host.Services, fixture.Factory.Services })
        {
            mode.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
                .Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters.ClockSkew
                .Should().BeLessThanOrEqualTo(TimeSpan.FromMinutes(5), "the cleanup counts on it");
        }

        await LogoutAsync(client, token);
        await using var scope = host.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<RevokedTokenStore>();
        var lastAcceptable = expiry.AddMinutes(5);

        await store.DeleteExpiredAsync(lastAcceptable);
        // 另一個實例的時鐘稍快時也還不能刪。
        await store.DeleteExpiredAsync(lastAcceptable.AddSeconds(59));
        (await IsRevokedAsync(store, token)).Should().BeTrue();
        using (var response = await SendAsync(client, HttpMethod.Get, Read, token))
            await ShouldBeRevokedAsync(response);

        await store.DeleteExpiredAsync(lastAcceptable.AddSeconds(61));
        (await IsRevokedAsync(store, token)).Should().BeFalse();
    }

    [Fact]
    public async Task TheCleanupJob_ForgetsExpiredTokens_AndKeepsTheRest()
    {
        var expired = Token();
        var live = Token();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<RevokedTokenStore>();
        await store.RevokeAsync(expired, DateTimeOffset.UtcNow.AddDays(-1));
        await store.RevokeAsync(live, DateTimeOffset.UtcNow.AddHours(1));
        // 同一份再寫一次不算錯。
        await store.RevokeAsync(live, DateTimeOffset.UtcNow.AddHours(1));
        using var job = new SignatureNonceCleanupBackgroundService(
            fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new BackgroundJobOptions { SignatureNonceCleanupInterval = TimeSpan.FromMilliseconds(50) }),
            TimeProvider.System, NullLogger<SignatureNonceCleanupBackgroundService>.Instance);

        await job.StartAsync(CancellationToken.None);
        for (var i = 0; i < 100 && await IsRevokedAsync(store, expired); i++)
            await Task.Delay(50);
        await job.StopAsync(CancellationToken.None);

        (await IsRevokedAsync(store, expired)).Should().BeFalse();
        (await IsRevokedAsync(store, live)).Should().BeTrue();
    }

    private static async Task<bool> IsRevokedAsync(RevokedTokenStore list, string token)
        => await list.CheckAsync(token, "logout-user", DateTimeOffset.UtcNow) == TokenRefusal.Revoked;

    private async Task ClearSecurityAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.SecurityEvents.ExecuteDeleteAsync();
        await db.SecurityEventAlerts.ExecuteDeleteAsync();
    }

    private WebApplicationFactory<Program> OidcHost(FakeIdentityProvider idp)
        => fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jwt:SigningKey", "");
            builder.UseSetting("Jwt:Authority", idp.Issuer);
            builder.UseSetting("Jwt:Audience", FakeIdentityProvider.Audience);
            builder.UseEnvironment("Development");
        });

    /// <summary>Other texts a lenient decoder reads as the same signature bytes.</summary>
    private static IEnumerable<string> SignatureSpellings(string token)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        var signature = token[(token.LastIndexOf('.') + 1)..];
        var head = token[..^signature.Length];
        // 最後一個字元有未使用的位元：換掉它們，解出來的位元組不變。
        var spare = signature.Length * 6 % 8;
        var last = alphabet.IndexOf(signature[^1], StringComparison.Ordinal);
        for (var bits = 1; bits < 1 << spare; bits++)
            yield return head + signature[..^1] + alphabet[last ^ bits];

        yield return token + "=";
        yield return token + "==";
        yield return head + signature.Replace('-', '+').Replace('_', '/');
    }

    private static async Task LogoutAsync(HttpClient client, string token)
    {
        using var response = await SendAsync(client, HttpMethod.Delete, Sessions, token);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string token)
    {
        using var response = await SendAsync(client, HttpMethod.Get, Read, token);
        return response.StatusCode;
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string url, string token)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return await client.SendAsync(request);
    }

    private static async Task ShouldBeRevokedAsync(HttpResponseMessage response, string because = "")
    {
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, because);
        response.Headers.WwwAuthenticate.ToString().Should().Be("Bearer error=\"invalid_token\"", because);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("errorCode").GetString().Should().Be("TOKEN_REVOKED", because);
    }

    /// <summary>The real list, with the lookups counted, or failing as an unreachable database would.</summary>
    internal sealed class Lookups
    {
        private int _count;

        public int Count => _count;

        public bool Fails { get; init; }

        public WebApplicationFactory<Program> On(WebApplicationFactory<Program> factory)
            => factory.WithWebHostBuilder(builder => builder.ConfigureServices(Register));

        public void Register(IServiceCollection services)
            => services.AddScoped<IRevokedTokens>(
                provider => new Counted(this, provider.GetRequiredService<RevokedTokenStore>()));

        private sealed class Counted(Lookups lookups, IRevokedTokens list) : IRevokedTokens
        {
            public Task RevokeAsync(string token, DateTimeOffset expiresAt, CancellationToken cancel = default)
                => list.RevokeAsync(token, expiresAt, cancel);

            public Task<TokenRefusal> CheckAsync(
                string token, string subject, DateTimeOffset issuedAt, CancellationToken cancel = default)
            {
                Interlocked.Increment(ref lookups._count);

                return lookups.Fails
                    ? Task.FromException<TokenRefusal>(new NpgsqlException("down", new TimeoutException()))
                    : list.CheckAsync(token, subject, issuedAt, cancel);
            }
        }
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex Parameter();
}
