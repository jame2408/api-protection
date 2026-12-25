using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>api-spec.md §2.2: bodies over 1 MiB are refused before anything reads them.</summary>
[Collection(MessagingTestGroup.Name)]
public class RequestBodyLimitTests(MessagingFixture fixture)
{
    private const int Limit = 1024 * 1024;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Body_OverTheLimit_IsRejectedWith413(bool chunked)
    {
        using var response = await PostAsync(Limit + 1, chunked);

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        problem.RootElement.GetProperty("errorCode").GetString().Should().Be("PAYLOAD_TOO_LARGE");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Body_AtTheLimit_ReachesTheEndpoint(bool chunked)
    {
        using var response = await PostAsync(Limit, chunked);

        // 通過上限後由端點自己的輸入驗證回應（name 超長）。
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Body_FromAnAnonymousCaller_IsRefusedBeforeItsSizeMatters(bool chunked)
    {
        using var response = await PostAsync(Limit + 1, chunked, authenticated: false);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private async Task<HttpResponseMessage> PostAsync(int size, bool chunked, bool authenticated = true)
    {
        const string prefix = """{"name":" """;
        const string suffix = "\"}";
        var body = Encoding.ASCII.GetBytes(prefix + new string('a', size - prefix.Length - suffix.Length) + suffix);
        var client = fixture.Factory.CreateClient();
        if (authenticated)
        {
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreatePlatformAdminToken());
        }
        // 不可 seek 的串流沒有 Content-Length。
        HttpContent content = chunked
            ? new StreamContent(new ForwardOnlyStream(body))
            : new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        return await client.PostAsync("/api/v1/admin/tenants", content);
    }

    private sealed class ForwardOnlyStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }
}
