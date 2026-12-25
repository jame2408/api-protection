using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.Tokens;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>What the symmetric mode accepts (api-spec.md §2.1), and the typ rule of both modes.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class TokenValidationTests(MessagingFixture fixture)
{
    private const string Read = "/api/v1/scopes";

    // 長到三種 HMAC 演算法都簽得出來。
    private static readonly byte[] LongKey = Encoding.ASCII.GetBytes(new string('k', 64));

    [Theory]
    [InlineData(SecurityAlgorithms.HmacSha256, HttpStatusCode.OK)]
    [InlineData(SecurityAlgorithms.HmacSha384, HttpStatusCode.Unauthorized)]
    [InlineData(SecurityAlgorithms.HmacSha512, HttpStatusCode.Unauthorized)]
    public async Task OnlyHs256_IsAccepted(string algorithm, HttpStatusCode expected)
    {
        await using var factory = Host(("Jwt:SigningKey", Convert.ToBase64String(LongKey)));
        var token = FakeIdentityProvider.Sign(Claims(), new SymmetricSecurityKey(LongKey), algorithm);

        (await StatusAsync(factory, token)).Should().Be(expected);
    }

    [Theory]
    [InlineData("this-api", "this-api", HttpStatusCode.OK)]
    [InlineData("this-api", "another-api", HttpStatusCode.Unauthorized)]
    [InlineData("this-api", null, HttpStatusCode.Unauthorized)]
    [InlineData(null, "another-api", HttpStatusCode.OK)]
    public async Task TheAudience_IsCheckedOnlyWhenConfigured(string? configured, string? carried, HttpStatusCode expected)
    {
        await using var factory = Host(("Jwt:Audience", configured ?? ""));
        var claims = Claims();
        if (carried is not null)
            claims["aud"] = carried;

        (await StatusAsync(factory, Token(null, claims))).Should().Be(expected);
    }

    [Theory]
    [InlineData(null, false, true)]
    [InlineData("\"JWT\"", false, true)]
    [InlineData("\"jwt\"", false, true)]
    [InlineData("\"at+jwt\"", false, true)]
    [InlineData("\"AT+JWT\"", false, true)]
    [InlineData("\"application/at+jwt\"", false, true)]
    [InlineData("\"logout+jwt\"", false, false)]
    [InlineData("\"JWS\"", false, false)]
    [InlineData("\"\"", false, false)]
    [InlineData("7", false, false)]
    [InlineData("null", false, false)]
    [InlineData("[\"JWT\"]", false, false)]
    [InlineData(null, true, false)]
    [InlineData("\"JWT\"", true, false)]
    [InlineData("\"at+jwt\"", true, true)]
    [InlineData("\"Application/AT+jwt\"", true, true)]
    public async Task TheTypHeader_MustNotNameAnotherKindOfToken(string? typ, bool required, bool accepted)
    {
        await using var factory = Host(("Jwt:RequireAccessTokenType", required ? "true" : "false"));

        (await StatusAsync(factory, Token(typ, Claims())))
            .Should().Be(accepted ? HttpStatusCode.OK : HttpStatusCode.Unauthorized);
    }

    private static Dictionary<string, object> Claims() => new()
    {
        ["sub"] = "typed-user",
        ["role"] = "PlatformAdmin",
        ["iat"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        ["exp"] = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds(),
    };

    // 權杖套件一律自己填 typ；要控制標頭只能自己組。
    private static string Token(string? typ, Dictionary<string, object> claims)
    {
        var header = typ is null ? "{\"alg\":\"HS256\"}" : $"{{\"alg\":\"HS256\",\"typ\":{typ}}}";
        var signed = Base64UrlEncoder.Encode(header) + "." + Base64UrlEncoder.Encode(JsonSerializer.Serialize(claims));
        var signature = HMACSHA256.HashData(
            Convert.FromBase64String(TestTokenFactory.SigningKeyBase64), Encoding.ASCII.GetBytes(signed));

        return signed + "." + Base64UrlEncoder.Encode(signature);
    }

    private WebApplicationFactory<Program> Host(params (string Key, string Value)[] settings)
        => fixture.Factory.WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);
        });

    private static async Task<HttpStatusCode> StatusAsync(WebApplicationFactory<Program> factory, string token)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.GetAsync(Read);

        return response.StatusCode;
    }
}
