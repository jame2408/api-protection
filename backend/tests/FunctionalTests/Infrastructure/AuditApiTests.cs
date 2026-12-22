using System.Net;
using System.Net.Http.Headers;
using ApiKeyManagement.FunctionalTests.Messaging;
using ApiKeyManagement.TestInfrastructure;
using FluentAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Audit endpoint cases that no .feature scenario exercises.</summary>
[Collection(MessagingTestGroup.Name)]
public class AuditApiTests(MessagingFixture fixture)
{
    private const string Logs = "/api/v1/tenants/tenant-api/audit-logs";

    [Fact]
    public async Task Search_ByAConsumer_IsForbidden()
    {
        using var client = CreateClient(TestTokenFactory.CreateConsumerToken(tenantId: "tenant-api"));

        using var response = await client.GetAsync(Logs);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private HttpClient CreateClient(string token)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }
}
