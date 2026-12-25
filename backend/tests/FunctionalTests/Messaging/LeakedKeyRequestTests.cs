using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Request shape of the leaked-key endpoint (api-spec §3.2.9).</summary>
[Collection(MessagingTestGroup.Name)]
public class LeakedKeyRequestTests(MessagingFixture fixture)
{
    [Theory]
    [InlineData("{}", "VALIDATION_ERROR:leaked_key_identifier_required")]
    [InlineData("""{"prefix":"  "}""", "VALIDATION_ERROR:leaked_key_identifier_required")]
    [InlineData("""{"apiKey":"apk_tenanta_prod_not-a-key"}""", "VALIDATION_ERROR:api_key_format_invalid")]
    [InlineData("""{"apiKey":"","prefix":"pk_live_abc"}""", "VALIDATION_ERROR:api_key_format_invalid")]
    public async Task UnusableRequest_IsRejected(string body, string errorCode)
    {
        using var response = await PostAsync(JsonSerializer.Deserialize<JsonElement>(body));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var text = await response.Content.ReadAsStringAsync();
        using var problem = JsonDocument.Parse(text);
        problem.RootElement.GetProperty("errorCode").GetString().Should().Be(errorCode);
        text.Should().NotContain("apk_", "a rejected key must not be echoed back");
    }

    private async Task<HttpResponseMessage> PostAsync(JsonElement body)
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestTokenFactory.CreateLeakReporterToken("secret-scanner"));

        return await client.PostAsJsonAsync("/internal/security/leaked-keys", body);
    }
}
