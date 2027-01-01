using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using RequestSigning.Client;
using RequestSigning.Gateway;
using Xunit;

namespace RequestSigning.Tests;

public sealed class GatewayTests : IAsyncLifetime
{
    private const string PublicAuthority = "api.example.com";
    private const string Body = "{\"item\":\"book\",\"qty\":1}";

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP384);
    private readonly ConcurrentQueue<JsonElement> _validations = new();
    private readonly ConcurrentQueue<Forwarded> _forwarded = new();
    private WebApplication _backend = null!;
    private WebApplication _gateway = null!;
    private HttpClient _client = null!;
    private string _backendUrl = "";
    private int _validateStatus = 200;
    private string _expectedServiceToken = "service-token";
    private object _validateResult = new
    {
        valid = true,
        keyId = "key-1",
        tenantId = "tenant-1",
        consumerId = "consumer-1",
    };

    private sealed record Forwarded(string Method, string Target, Dictionary<string, string> Headers, string Body);

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _backend = builder.Build();
        _backend.Run(HandleBackendAsync);
        await _backend.StartAsync();
        var backendUrl = _backend.Urls.First();

        _backendUrl = backendUrl;
        await StartGatewayAsync(
        [
            ("GET", "/orders", "orders:read"),
            ("POST", "/orders", "orders:write"),
            ("GET", "/orders/export", "orders:export"),
        ]);
    }

    private async Task StartGatewayAsync((string Method, string Prefix, string Scope)[] routes, params string[] extra)
    {
        List<string> args =
        [
            "--urls=http://127.0.0.1:0",
            $"--Gateway:ValidateKeyUrl={_backendUrl}/api/internal/v1/validate-key",
            "--Gateway:ServiceToken=service-token",
            $"--Gateway:PublicAuthority={PublicAuthority}",
            $"--Gateway:Upstream={_backendUrl}",
            "--Gateway:Environment=Sandbox",
            "--Gateway:MaxBodyBytes=64",
            .. extra,
        ];
        for (var i = 0; i < routes.Length; i++)
        {
            args.Add($"--Gateway:Routes:{i}:Method={routes[i].Method}");
            args.Add($"--Gateway:Routes:{i}:PathPrefix={routes[i].Prefix}");
            args.Add($"--Gateway:Routes:{i}:Scope={routes[i].Scope}");
        }

        _gateway = GatewayApp.Create([.. args]);
        await _gateway.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri(_gateway.Urls.First()) };
    }

    private async Task RestartGatewayAsync((string Method, string Prefix, string Scope)[] routes, params string[] extra)
    {
        _client.Dispose();
        await _gateway.DisposeAsync();
        await StartGatewayAsync(routes, extra);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _gateway.DisposeAsync();
        await _backend.DisposeAsync();
        _key.Dispose();
    }

    [Fact]
    public async Task SignedPost_ReportsFactsItComputedAndForwardsOnlyVerifiedContent()
    {
        using var request = await SignedAsync(HttpMethod.Post, "/orders/a%20b?q=%E8%A8%82+x", Body);
        request.Headers.Add("X-Tenant-Id", "spoofed");
        request.Headers.Add("X-HTTP-Method-Override", "DELETE");

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = _validations.Should().ContainSingle().Subject;
        payload.GetProperty("requestedScope").GetString().Should().Be("orders:write");
        payload.GetProperty("environment").GetString().Should().Be("Sandbox");
        payload.GetProperty("sourceIp").GetString().Should().Be("127.0.0.1");
        var facts = payload.GetProperty("signature");
        facts.GetProperty("method").GetString().Should().Be("POST");
        facts.GetProperty("authority").GetString().Should().Be(PublicAuthority);
        facts.GetProperty("path").GetString().Should().Be("/orders/a%20b");
        facts.GetProperty("query").GetString().Should().Be("?q=%E8%A8%82+x");
        facts.GetProperty("contentType").GetString().Should().Be("application/json");
        facts.GetProperty("bodySha256").GetString().Should().Be(Sha256(Body));
        facts.GetProperty("contentDigest").GetString().Should().Be($"sha-256=:{Sha256(Body)}:");
        VerifiesOverReportedFacts(facts).Should().BeTrue();

        var forwarded = _forwarded.Should().ContainSingle().Subject;
        forwarded.Target.Should().Be("/orders/a%20b?q=%E8%A8%82+x");
        forwarded.Body.Should().Be(Body);
        forwarded.Headers["X-Tenant-Id"].Should().Be("tenant-1");
        forwarded.Headers["X-Consumer-Id"].Should().Be("consumer-1");
        forwarded.Headers["X-Api-Key-Id"].Should().Be("key-1");
        forwarded.Headers.Keys.Should().NotContain(["Signature", "Signature-Input", "X-HTTP-Method-Override"]);
    }

    [Fact]
    public async Task SignedGet_ReportsEmptyQueryAsQuestionMarkAndNoContentFields()
    {
        using var request = await SignedAsync(HttpMethod.Get, "/orders/1");

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var facts = _validations.Single().GetProperty("signature");
        facts.GetProperty("query").GetString().Should().Be("?");
        facts.GetProperty("bodySha256").GetString().Should().Be(Sha256(""));
        facts.TryGetProperty("contentType", out _).Should().BeFalse();
        facts.TryGetProperty("contentDigest", out _).Should().BeFalse();
        VerifiesOverReportedFacts(facts).Should().BeTrue();
    }

    [Fact]
    public async Task TamperedBody_IsReportedByItsOwnHashNotTheHeader()
    {
        using var request = await SignedAsync(HttpMethod.Post, "/orders", Body);
        const string tampered = "{\"item\":\"book\",\"qty\":9}";
        var headers = request.Content!.Headers;
        var replacement = new ByteArrayContent(Encoding.UTF8.GetBytes(tampered));
        replacement.Headers.TryAddWithoutValidation("Content-Type", headers.NonValidated["Content-Type"].ToString());
        replacement.Headers.TryAddWithoutValidation("Content-Digest", headers.NonValidated["Content-Digest"].ToString());
        request.Content = replacement;
        _validateResult = new { valid = false, errorCode = "CONTENT_DIGEST_MISMATCH", httpStatusHint = 401 };

        using var response = await _client.SendAsync(request);

        var facts = _validations.Single().GetProperty("signature");
        facts.GetProperty("bodySha256").GetString().Should().Be(Sha256(tampered));
        facts.GetProperty("contentDigest").GetString().Should().Be($"sha-256=:{Sha256(Body)}:");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().Should().Be("Signature realm=\"api.example.com\"");
        (await response.Content.ReadAsStringAsync()).Should().Contain("CONTENT_DIGEST_MISMATCH");
        _forwarded.Should().BeEmpty();
    }

    [Fact]
    public async Task RejectedValidation_UsesStatusHintAndDoesNotForward()
    {
        _validateResult = new { valid = false, errorCode = "SCOPE_INSUFFICIENT", httpStatusHint = 403 };
        using var request = await SignedAsync(HttpMethod.Get, "/orders/1");

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _forwarded.Should().BeEmpty();
    }

    [Fact]
    public async Task ValidationServiceFailure_FailsClosed()
    {
        _validateStatus = 500;
        using var request = await SignedAsync(HttpMethod.Get, "/orders/1");

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        _forwarded.Should().BeEmpty();
    }

    [Fact]
    public async Task UnsignedRequest_IsRejectedWithoutCallingValidation()
    {
        using var response = await _client.GetAsync("/orders/1");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().Should().Be("Signature realm=\"api.example.com\"");
        _validations.Should().BeEmpty();
        _forwarded.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OversizedBody_IsRejectedBeforeValidation(bool chunked)
    {
        using var request = await SignedAsync(HttpMethod.Post, "/orders", new string('x', 65));
        request.Headers.TransferEncodingChunked = chunked;

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        _validations.Should().BeEmpty();
        _forwarded.Should().BeEmpty();
    }

    [Theory]
    [InlineData("/orders/%2e%2e/admin", HttpStatusCode.BadRequest)]
    [InlineData("/orders/a%2Fb", HttpStatusCode.BadRequest)]
    [InlineData("/orders/..%5Cadmin", HttpStatusCode.BadRequest)]
    [InlineData("/orders/%65xport", HttpStatusCode.BadRequest)]
    [InlineData("/orders/%2D", HttpStatusCode.BadRequest)]
    [InlineData("/orders/a%c3%a9", HttpStatusCode.BadRequest)]
    [InlineData("/orders/a%zz", HttpStatusCode.BadRequest)]
    [InlineData("/orders/a%2", HttpStatusCode.BadRequest)]
    [InlineData("/orders/%2565xport", HttpStatusCode.BadRequest)]
    [InlineData("/orders/..;/admin", HttpStatusCode.BadRequest)]
    [InlineData("/orders/export;v=1", HttpStatusCode.BadRequest)]
    [InlineData("/orders/export%3Bv=1", HttpStatusCode.BadRequest)]
    [InlineData("/orders/export%00", HttpStatusCode.BadRequest)]
    [InlineData("/orders/export%0A", HttpStatusCode.BadRequest)]
    [InlineData("/orders/export%7F", HttpStatusCode.BadRequest)]
    [InlineData("/orders//export", HttpStatusCode.BadRequest)]
    [InlineData("/orders/EXPORT", HttpStatusCode.BadRequest)]
    [InlineData("/orders/Export/1", HttpStatusCode.BadRequest)]
    [InlineData("/ORDERS/export", HttpStatusCode.NotFound)]
    [InlineData("/ordersevil", HttpStatusCode.NotFound)]
    [InlineData("/admin", HttpStatusCode.NotFound)]
    public async Task AmbiguousOrUnmappedPath_IsRejectedBeforeValidation(string path, HttpStatusCode expected)
    {
        using var response = await SendUnverifiedAsync(path);

        response.StatusCode.Should().Be(expected);
        _validations.Should().BeEmpty();
        _forwarded.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, "/orders/export", "orders:export")]
    [InlineData(false, "/orders/export/2026", "orders:export")]
    [InlineData(false, "/orders/exports", "orders:read")]
    [InlineData(false, "/orders/AbC", "orders:read")]
    [InlineData(true, "/orders/export", "orders:export")]
    [InlineData(true, "/orders/export/2026", "orders:export")]
    [InlineData(true, "/orders/exports", "orders:read")]
    public async Task RequiredScope_ComesFromTheLongestPrefixWhateverTheConfigurationOrder(
        bool reversed, string path, string scope)
    {
        (string, string, string)[] routes =
            [("GET", "/orders", "orders:read"), ("GET", "/orders/export", "orders:export")];
        await RestartGatewayAsync(reversed ? [.. routes.Reverse()] : routes);

        using var response = await SendUnverifiedAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        _validations.Single().GetProperty("requestedScope").GetString().Should().Be(scope);
    }

    [Fact]
    public async Task CaseSensitiveUpstream_TreatsDifferentlyCasedPathsAsDifferentResources()
    {
        await RestartGatewayAsync(
            [("GET", "/orders", "orders:read"), ("GET", "/orders/export", "orders:export")],
            "--Gateway:CaseInsensitiveUpstream=false");

        using var response = await SendUnverifiedAsync("/orders/EXPORT");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        _validations.Single().GetProperty("requestedScope").GetString().Should().Be("orders:read");
    }

    [Fact]
    public async Task BearerKey_IsValidatedWithTheGatewaysOwnFactsAndNotForwarded()
    {
        using var request = BearerRequest(HttpMethod.Post, "/orders", Body);
        request.Content!.Headers.Add("Content-Digest", "sha-256=:unverified:");

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = _validations.Should().ContainSingle().Subject;
        payload.GetProperty("apiKey").GetString().Should().Be("sk_test_value");
        payload.GetProperty("requestedScope").GetString().Should().Be("orders:write");
        payload.GetProperty("environment").GetString().Should().Be("Sandbox");
        payload.GetProperty("sourceIp").GetString().Should().Be("127.0.0.1");
        payload.TryGetProperty("signature", out _).Should().BeFalse();
        var forwarded = _forwarded.Should().ContainSingle().Subject;
        forwarded.Body.Should().Be(Body);
        forwarded.Headers["X-Tenant-Id"].Should().Be("tenant-1");
        forwarded.Headers.Keys.Should().NotContain(["Authorization", "Content-Digest"]);
    }

    [Fact]
    public async Task BearerKey_IsValidatedEveryTimeWithoutCaching()
    {
        foreach (var _ in Enumerable.Range(0, 2))
        {
            using var request = BearerRequest(HttpMethod.Get, "/orders/1");
            using var response = await _client.SendAsync(request);
        }

        _validations.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(401, "KEY_REVOKED", "Bearer realm=\"api.example.com\"")]
    [InlineData(403, "SCOPE_INSUFFICIENT", "")]
    public async Task BearerKey_RejectedValidation_IsNotForwarded(int status, string errorCode, string challenge)
    {
        _validateResult = new { valid = false, errorCode, httpStatusHint = status };
        using var request = BearerRequest(HttpMethod.Get, "/orders/1");

        using var response = await _client.SendAsync(request);

        ((int)response.StatusCode).Should().Be(status);
        response.Headers.WwwAuthenticate.ToString().Should().Be(challenge);
        (await response.Content.ReadAsStringAsync()).Should().Contain(errorCode);
        _forwarded.Should().BeEmpty();
    }

    [Fact]
    public async Task BearerKey_ValidationServiceFailure_FailsClosed()
    {
        _validateStatus = 500;
        using var request = BearerRequest(HttpMethod.Get, "/orders/1");

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        _forwarded.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Bearer ")]
    [InlineData("Basic dXNlcjpwYXNz")]
    public async Task WithoutABearerKeyOrSignature_ValidationIsNotCalled(string authorization)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/orders/1");
        request.Headers.TryAddWithoutValidation("Authorization", authorization);

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _validations.Should().BeEmpty();
        _forwarded.Should().BeEmpty();
    }

    [Fact]
    public async Task HalfASignature_DoesNotFallBackToTheBearerKey()
    {
        using var request = BearerRequest(HttpMethod.Get, "/orders/1");
        request.Headers.Add("Signature", "sig1=:AAAA:");

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _validations.Should().BeEmpty();
        _forwarded.Should().BeEmpty();
    }

    [Fact]
    public async Task ServiceTokenFile_IsReadOnEveryCallAndFailsClosedWhenMissing()
    {
        var file = Path.GetTempFileName();
        try
        {
            await RestartGatewayAsync([("GET", "/orders", "orders:read")], $"--Gateway:ServiceTokenFile={file}");
            foreach (var token in (string[])["first", "renewed"])
            {
                await File.WriteAllTextAsync(file, token + "\n");
                _expectedServiceToken = token;
                using var request = BearerRequest(HttpMethod.Get, "/orders/1");
                using var response = await _client.SendAsync(request);
                response.StatusCode.Should().Be(HttpStatusCode.OK);
            }

            File.Delete(file);
            using var last = BearerRequest(HttpMethod.Get, "/orders/1");
            using var rejected = await _client.SendAsync(last);

            rejected.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            _forwarded.Should().HaveCount(2);
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static HttpRequestMessage BearerRequest(HttpMethod method, string target, string? body = null)
    {
        var request = new HttpRequestMessage(method, target);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "sk_test_value");
        if (body is not null)
        {
            request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        return request;
    }

    /// <summary>路徑原樣送出；簽章只是佔位，驗章在本系統（這裡是替身）。</summary>
    private async Task<HttpResponseMessage> SendUnverifiedAsync(string path)
    {
        var raw = new Uri(
            _client.BaseAddress + path[1..],
            new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true });
        using var request = new HttpRequestMessage(HttpMethod.Get, raw);
        request.Headers.Add("Signature-Input", "sig1=()");
        request.Headers.Add("Signature", "sig1=:AAAA:");
        return await _client.SendAsync(request);
    }

    [Fact]
    public async Task ContentEncoding_IsRejectedBecauseItIsNotCoveredByTheSignature()
    {
        using var request = await SignedAsync(HttpMethod.Post, "/orders", Body);
        request.Content!.Headers.ContentEncoding.Add("gzip");

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        _validations.Should().BeEmpty();
    }

    /// <summary>環境沒有預設值：猜錯只會讓漏設定的 Gateway 看起來正常。</summary>
    [Theory]
    [InlineData("")]
    [InlineData("production")]
    [InlineData("Staging")]
    public async Task WithoutAKnownEnvironment_TheGatewayDoesNotStart(string environment)
    {
        var start = () => RestartGatewayAsync(
            [("GET", "/orders", "orders:read")], $"--Gateway:Environment={environment}");

        await start.Should().ThrowAsync<InvalidOperationException>().WithMessage("Gateway:Environment*");
    }

    /// <summary>對外主機名稱簽章，實際連到 Gateway 的監聽位址（模擬前面有 LB 改寫 Host 的部署）。</summary>
    private async Task<HttpRequestMessage> SignedAsync(HttpMethod method, string target, string? body = null)
    {
        var request = new HttpRequestMessage(method, target);
        var publicRequest = new HttpRequestMessage(method, $"https://{PublicAuthority}{target}");
        if (body is not null)
        {
            publicRequest.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            publicRequest.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        await new RequestSigningHandler("key-1", _key).SignAsync(publicRequest);
        request.RequestUri = new Uri(_client.BaseAddress!, target);
        request.Content = publicRequest.Content;
        foreach (var header in publicRequest.Headers.NonValidated)
        {
            request.Headers.TryAddWithoutValidation(header.Key, header.Value.ToString());
        }

        return request;
    }

    private bool VerifiesOverReportedFacts(JsonElement facts)
    {
        string Fact(string name) => facts.GetProperty(name).GetString()!;

        var components = new List<(string, string)>
        {
            ("@method", Fact("method")),
            ("@authority", Fact("authority")),
            ("@path", Fact("path")),
            ("@query", Fact("query")),
        };
        if (facts.TryGetProperty("contentDigest", out _))
        {
            components.Add(("content-type", Fact("contentType")));
            components.Add(("content-digest", Fact("contentDigest")));
        }

        var signatureBase = SignatureProfile.BuildSignatureBase(components, Fact("signatureInput")["sig1=".Length..]);
        return SignatureProfile.Verify(
            _key, signatureBase, Convert.FromBase64String(Fact("signature")["sig1=:".Length..^1]));
    }

    private async Task HandleBackendAsync(HttpContext context)
    {
        var body = await new StreamReader(context.Request.Body).ReadToEndAsync();
        if (context.Request.Path == "/api/internal/v1/validate-key")
        {
            context.Request.Headers.Authorization.ToString().Should().Be($"Bearer {_expectedServiceToken}");
            _validations.Enqueue(JsonDocument.Parse(body).RootElement.Clone());
            context.Response.StatusCode = _validateStatus;
            await context.Response.WriteAsJsonAsync(_validateResult);
            return;
        }

        _forwarded.Enqueue(new Forwarded(
            context.Request.Method,
            context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()!.RawTarget,
            context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase),
            body));
        await context.Response.WriteAsync("upstream ok");
    }

    private static string Sha256(string content) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
}
