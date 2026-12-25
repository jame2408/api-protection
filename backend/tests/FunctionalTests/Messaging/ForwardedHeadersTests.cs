using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>
/// ADR-034 §3: the source IP written to the audit context, with and without trusted proxies.
/// Observed on the outbox row of a revocation.
/// </summary>
[Collection(MessagingTestGroup.Name)]
public class ForwardedHeadersTests(MessagingFixture fixture)
{
    // 10.1/16 代表管理介面的 Pod，10.2/16 代表 Ingress。
    private const string Bff = "10.1.0.5";
    private const string Ingress = "10.2.0.9";
    private const string Client = "203.0.113.7";

    private static readonly string[] Trusted = ["10.1.0.0/16", "10.2.0.0/16"];

    [Fact]
    public async Task WithoutKnownNetworks_TheHeaderIsIgnored()
        => (await SourceIpAsync([], peer: Bff, forwardedFor: Client)).Should().Be(Bff);

    [Fact]
    public async Task WithoutKnownNetworks_LoopbackIsNotTrustedEither()
        => (await SourceIpAsync([], peer: "127.0.0.1", forwardedFor: Client)).Should().Be("127.0.0.1");

    [Fact]
    public async Task ByDefault_OnlyOneHopIsWalkedBack()
        => (await SourceIpAsync(Trusted, Bff, Client + ", " + Ingress, forwardLimit: null)).Should().Be(Ingress);

    [Theory]
    [InlineData(Bff, Client, Client)]
    [InlineData(Bff, Client + ", " + Ingress, Client)]
    [InlineData("::ffff:" + Bff, Client, Client)]
    public async Task FromATrustedProxy_TheOriginalAddressIsRecorded(string peer, string forwardedFor, string expected)
        => (await SourceIpAsync(Trusted, peer, forwardedFor)).Should().Be(expected);

    [Theory]
    [InlineData("192.0.2.1", Client, "192.0.2.1")]
    [InlineData("127.0.0.1", Client, "127.0.0.1")]
    [InlineData("::1", Client, "::1")]
    public async Task FromAnUntrustedPeer_TheHeaderIsIgnored(string peer, string forwardedFor, string expected)
        => (await SourceIpAsync(Trusted, peer, forwardedFor)).Should().Be(expected);

    [Theory]
    // 用戶端自己先塞一筆假的：走到第一個不受信任的位址就停。
    [InlineData("198.51.100.99, " + Client + ", " + Ingress, Client)]
    [InlineData("198.51.100.99, " + Client, Client)]
    // 偽造成信任網段也一樣，最多只回推設定的跳數。
    [InlineData("198.51.100.99, 10.2.0.1, " + Ingress, "10.2.0.1")]
    public async Task AForgedLeftmostEntry_IsNotUsed(string forwardedFor, string expected)
        => (await SourceIpAsync(Trusted, Bff, forwardedFor)).Should().Be(expected);

    private async Task<string?> SourceIpAsync(
        string[] knownNetworks, string peer, string forwardedFor, string? forwardLimit = "2")
    {
        using var factory = fixture.Factory.WithWebHostBuilder(builder =>
        {
            for (var i = 0; i < knownNetworks.Length; i++)
                builder.UseSetting($"ForwardedHeaders:KnownNetworks:{i}", knownNetworks[i]);
            if (forwardLimit is not null)
                builder.UseSetting("ForwardedHeaders:ForwardLimit", forwardLimit);
            builder.ConfigureServices(services =>
                services.AddSingleton<IStartupFilter>(new PeerAddress(IPAddress.Parse(peer))));
        });
        var keyId = await SeedKeyAsync(factory);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tenants/tenant-xff/keys/{keyId}/revoke");
        request.Headers.Authorization = new("Bearer", TestTokenFactory.CreatePlatformAdminToken());
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        request.Content = JsonContent.Create(new { reason = "forwarded headers" });
        using var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = factory.Services.CreateScope();
        var row = await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages
            .AsNoTracking()
            .SingleAsync(m => m.EventType == "KeyRevoked" && m.AggregateId == keyId.ToString());

        return JsonDocument.Parse(row.Context!).RootElement.GetProperty("sourceIp").GetString();
    }

    /// <summary>TestServer has no connection; this stands in for the socket peer, ahead of the whole pipeline.</summary>
    private sealed class PeerAddress(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                context.Connection.RemoteIpAddress = address;
                return following(context);
            });
            next(app);
        };
    }

    private static async Task<Guid> SeedKeyAsync(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (key, _) = ApiKey.Create(
            "consumer-xff", "tenant-xff", $"xff-{Guid.NewGuid():N}", "Production", ["seed:read"],
            DateTimeOffset.UtcNow.AddDays(30), Guid.NewGuid(),
            scope.ServiceProvider.GetRequiredService<IApiKeyHasher>());
        db.ApiKeys.Add(key);
        await db.SaveChangesAsync();

        return key.Id;
    }
}
