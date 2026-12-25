using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>RFC 6750 §3 challenges and the Cache-Control of every response (api-spec.md §2.4).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed partial class HttpHeaderTests(MessagingFixture fixture)
{
    private const string Read = "/api/v1/scopes";

    [Theory]
    [InlineData(null)]
    [InlineData("Basic dXNlcjpwYXNz")]
    public async Task WithoutABearerToken_TheChallengeNamesTheRealm(string? authorization)
    {
        using var response = await GetAsync(Read, authorization);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Challenge(response).Should().Be("Bearer realm=\"apikeymgmt\"");
    }

    public static TheoryData<string> UnusableTokens => new()
    {
        "not-a-token",
        TestTokenFactory.CreateExpiredToken(),
        TestTokenFactory.CreateTokenSignedWithAnotherKey(),
    };

    /// <summary>The exception message may quote the token, so none of it goes back.</summary>
    [Theory]
    [MemberData(nameof(UnusableTokens))]
    public async Task AnUnusableToken_IsInvalidTokenWithoutDetails(string token)
    {
        using var response = await GetAsync(Read, "Bearer " + token);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Challenge(response).Should().Be("Bearer realm=\"apikeymgmt\", error=\"invalid_token\"");
    }

    public static TheoryData<string, string> Forbidden => new()
    {
        // 角色不足。
        { "/api/v1/admin/tenants", TestTokenFactory.CreateTenantAdminToken() },
        // 跨租戶。
        { "/api/v1/tenants/tenant-2/consumers", TestTokenFactory.CreateTenantAdminToken() },
    };

    [Theory]
    [MemberData(nameof(Forbidden))]
    public async Task ARefusedToken_IsInsufficientScope(string path, string token)
    {
        using var response = await GetAsync(path, "Bearer " + token);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        Challenge(response).Should().Be("Bearer error=\"insufficient_scope\"");
    }

    [Fact]
    public async Task ASuccessfulResponse_HasNoChallenge_AndIsNotStored()
    {
        using var response = await GetAsync(Read, "Bearer " + TestTokenFactory.CreatePlatformAdminToken(name: Guid.NewGuid().ToString()));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        Challenge(response).Should().BeEmpty();
        CacheControl(response).Should().Be("no-store");
    }

    [Fact]
    public async Task EveryEndpoint_AnswersNoStore()
    {
        // 次數限制與本測試無關，而且匿名的額度是整個測試共用的。
        await using var factory = fixture.Factory.WithWebHostBuilder(
            builder => builder.UseSetting("ManagementRateLimit:Enabled", "false"));
        using var client = factory.CreateClient();
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(e => (
                Method: e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods[0] ?? "GET",
                Url: Parameter().Replace(e.RoutePattern.RawText!, "11111111-1111-1111-1111-111111111111")))
            .ToList();

        endpoints.Should().HaveCountGreaterThan(40).And.Contain(("GET", "/health/ready"));
        foreach (var (method, url) in endpoints)
        {
            // 匿名看 401；帶權杖看端點自己的回應（空的 body，不會改到資料）。
            // 掃描會打到登出端點；人的權杖要自己獨有，否則會連別的測試的權杖一起作廢。
            var caller = url.Contains("internal", StringComparison.Ordinal)
                ? TestTokenFactory.CreateTokenFor(url)
                : TestTokenFactory.CreatePlatformAdminToken("header-scan", Guid.NewGuid().ToString());
            foreach (var token in new[] { null, caller })
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), url);
                if (token is not null)
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (method is "POST" or "PUT" or "PATCH")
                    request.Content = JsonContent.Create(new { });
                using var response = await client.SendAsync(request);

                CacheControl(response).Should().Be("no-store", "{0} {1} answered {2}", method, url, response.StatusCode);
            }
        }

        using var unknown = await client.GetAsync("/nowhere");
        CacheControl(unknown).Should().Be("no-store");
    }

    private async Task<HttpResponseMessage> GetAsync(string path, string? authorization)
    {
        using var client = fixture.Factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (authorization is not null)
            request.Headers.TryAddWithoutValidation("Authorization", authorization);

        return await client.SendAsync(request);
    }

    private static string Challenge(HttpResponseMessage response)
        => response.Headers.NonValidated.TryGetValues("WWW-Authenticate", out var values) ? values.ToString() : "";

    private static string CacheControl(HttpResponseMessage response)
        => response.Headers.NonValidated.TryGetValues("Cache-Control", out var values) ? values.ToString() : "";

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex Parameter();
}
