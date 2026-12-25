using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>A malformed call is the Gateway's error, not a verdict on the key (api-spec §4.1).</summary>
[Collection(MessagingTestGroup.Name)]
public class ValidateKeyRequestTests(MessagingFixture fixture)
{
    [Theory]
    [InlineData("""{"sourceIp":"203.0.113.9","requestedScope":"orders:read"}""")]
    [InlineData("""{"apiKey":"apk_x","requestedScope":"orders:read"}""")]
    [InlineData("""{"apiKey":"apk_x","sourceIp":"203.0.113.9"}""")]
    [InlineData("""{"apiKey":"apk_x","sourceIp":" ","requestedScope":"orders:read"}""")]
    public async Task MissingRequiredField_IsAValidationError(string body)
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestTokenFactory.CreateKeyValidatorToken("gateway"));

        using var response = await client.PostAsJsonAsync(
            "/api/internal/v1/validate-key", JsonSerializer.Deserialize<JsonElement>(body));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        problem.RootElement.GetProperty("errorCode").GetString().Should().Be("VALIDATION_ERROR:required_field_missing");
    }
}
