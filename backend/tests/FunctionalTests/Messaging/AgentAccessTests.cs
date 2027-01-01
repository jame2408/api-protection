using System.Net;
using System.Net.Http.Headers;
using System.Text;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>How an AI agent's token is told apart and what it may reach (ADR-062).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class AgentAccessTests(MessagingFixture fixture)
{
    private const string Read = "/api/v1/scopes";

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
    public async Task WithoutAgentClients_TheClientClaimsAreNotLookedAt(string clientClaims)
    {
        var status = await StatusAsync(fixture.Factory, Token(clientClaims));

        status.Should().Be(HttpStatusCode.OK);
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

    private static async Task<HttpStatusCode> StatusAsync(WebApplicationFactory<Program> host, string token)
    {
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.GetAsync(Read);

        return response.StatusCode;
    }
}
