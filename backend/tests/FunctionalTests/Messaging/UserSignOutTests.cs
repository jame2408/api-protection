using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.Audit.RecordAuditEntry;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>An administrator ends every session of a user (api-spec.md §3.8.4).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class UserSignOutTests(MessagingFixture fixture)
{
    private const string SignOut = "/api/v1/admin/users/sign-out";
    private const string Read = "/api/v1/scopes";

    private readonly string _user = $"user-{Guid.NewGuid():N}";
    private readonly string _admin = $"admin-{Guid.NewGuid():N}";

    private DateTimeOffset HostNow => fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();

    [Theory]
    [InlineData("PlatformAdmin")]
    [InlineData("SecurityAdmin")]
    public async Task AfterSignOut_EveryTokenOfTheUser_IsRefused_AndOthersAreNot(string role)
    {
        using var client = fixture.Factory.CreateClient();
        var first = TestTokenFactory.CreatePlatformAdminToken(_user);
        var second = TestTokenFactory.CreateTenantAdminToken(_user);
        var other = TestTokenFactory.CreatePlatformAdminToken($"{_user}-other");

        using var response = await PostAsync(client, AdminToken(role), new { subject = _user, reason = "stolen laptop" });

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("subject", "revokedBefore");
        body.RootElement.GetProperty("subject").GetString().Should().Be(_user);
        body.RootElement.GetProperty("revokedBefore").GetDateTimeOffset()
            .Should().BeCloseTo(HostNow, TimeSpan.FromMilliseconds(1));
        foreach (var token in new[] { first, second })
            await ShouldBeRefusedAsync(client, token);
        (await StatusAsync(client, other)).Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("TenantAdmin")]
    [InlineData("Consumer")]
    [InlineData("KeyValidator")]
    [InlineData("KeyLocker")]
    public async Task OnlyPlatformAndSecurityAdmins_MaySignSomeoneOut(string role)
    {
        using var client = fixture.Factory.CreateClient();
        var token = role switch
        {
            "TenantAdmin" => TestTokenFactory.CreateTenantAdminToken(),
            "Consumer" => TestTokenFactory.CreateConsumerToken(),
            "KeyValidator" => TestTokenFactory.CreateKeyValidatorToken(),
            _ => TestTokenFactory.CreateKeyLockerToken(),
        };

        using var response = await PostAsync(client, token, new { subject = _user, reason = "x" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await StatusAsync(client, TestTokenFactory.CreatePlatformAdminToken(_user))).Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(null, 5, "VALIDATION_ERROR:subject_required")]
    [InlineData(0, 5, "VALIDATION_ERROR:subject_required")]
    [InlineData(201, 5, "VALIDATION_ERROR:subject_too_long")]
    [InlineData(5, null, "VALIDATION_ERROR:reason_required")]
    [InlineData(5, 0, "VALIDATION_ERROR:reason_required")]
    [InlineData(5, 1001, "VALIDATION_ERROR:reason_too_long")]
    public async Task SubjectAndReason_AreRequiredAndBounded(int? subject, int? reason, string error)
    {
        using var client = fixture.Factory.CreateClient();

        using var response = await PostAsync(client, AdminToken(), new
        {
            subject = subject is { } s ? new string('s', s) : null,
            reason = reason is { } r ? new string('r', r) : null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("errorCode").GetString().Should().Be(error);
    }

    [Fact]
    public async Task TheLongestSubjectAndReason_AreAccepted()
    {
        using var client = fixture.Factory.CreateClient();
        var subject = _user.PadRight(200, 's');

        using var response = await PostAsync(client, AdminToken(), new { subject, reason = new string('r', 1000) });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await ShouldBeRefusedAsync(client, TestTokenFactory.CreatePlatformAdminToken(subject));
    }

    // IdP 的時鐘可能較快：之後 60 秒內簽發的一併拒絕。
    [Fact]
    public async Task TokensIssuedUpToSixtySecondsAfter_AreRefused_LaterOnesAreNot()
    {
        using var client = fixture.Factory.CreateClient();
        var revokedBefore = await SignOutAsync(client);
        var second = DateTimeOffset.FromUnixTimeSeconds(revokedBefore.ToUnixTimeSeconds());

        await ShouldBeRefusedAsync(client, TestTokenFactory.CreateTokenIssuedAt(second.AddSeconds(60), _user));
        (await StatusAsync(client, TestTokenFactory.CreateTokenIssuedAt(second.AddSeconds(61), _user)))
            .Should().Be(HttpStatusCode.OK);
    }

    // 沒有簽發時間，或比登出紀錄保存得還久：無從得知是否被強制登出過。
    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData(-1, HttpStatusCode.Unauthorized)]
    [InlineData(1, HttpStatusCode.OK)]
    public async Task APersonsToken_MustSayWhenItWasIssued_WithinTheTimeSignOutsAreKept(
        int? secondsAfterTheLimit, HttpStatusCode expected)
    {
        using var client = fixture.Factory.CreateClient();
        var limit = DateTimeOffset.FromUnixTimeSeconds(HostNow.AddDays(-365).ToUnixTimeSeconds());
        var issuedAt = secondsAfterTheLimit is { } seconds ? limit.AddSeconds(seconds) : (DateTimeOffset?)null;

        using var response = await GetAsync(client, TestTokenFactory.CreateTokenIssuedAt(issuedAt, _user));

        response.StatusCode.Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-400)]
    public async Task AMachinesToken_NeedsNoIssueTime(int? daysAgo)
    {
        using var client = fixture.Factory.CreateClient();
        var token = TestTokenFactory.CreateTokenIssuedAt(
            daysAgo is { } days ? HostNow.AddDays(days) : null, "gateway", "KeyValidator");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/internal/v1/validate-key")
        {
            Content = JsonContent.Create(new { apiKey = "nope", requiredScopes = Array.Empty<string>() }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);

        response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData(0, HttpStatusCode.OK)]
    [InlineData(-366, HttpStatusCode.Unauthorized)]
    public async Task WithAnIdentityProvider_TheSameHolds(int daysAgo, HttpStatusCode expected)
    {
        await using var idp = await FakeIdentityProvider.StartAsync();
        await using var host = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jwt:SigningKey", "");
            builder.UseSetting("Jwt:Authority", idp.Issuer);
            builder.UseSetting("Jwt:Audience", FakeIdentityProvider.Audience);
            builder.UseEnvironment("Development");
        });
        using var client = host.CreateClient();
        var claims = idp.Claims();
        claims["iat"] = HostNow.AddDays(daysAgo).ToUnixTimeSeconds();

        using var response = await GetAsync(client, idp.Sign(claims));

        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task AnotherReplica_RefusesAtOnce_AndAnEarlierClockDoesNotMoveTheTimeBack()
    {
        var behind = new ManualTimeProvider();
        behind.Advance(HostNow.AddMinutes(-30) - behind.GetUtcNow());
        await using var slow = fixture.Factory.WithWebHostBuilder(builder => builder.ConfigureServices(
            services => services.AddSingleton<TimeProvider>(behind)));
        using var here = fixture.Factory.CreateClient();
        using var there = slow.CreateClient();
        var token = TestTokenFactory.CreateTokenIssuedAt(HostNow, _user);
        // 先讓另一個副本看過它：若有快取，這裡就會留下「有效」。
        (await StatusAsync(there, token)).Should().Be(HttpStatusCode.OK);

        var first = await SignOutAsync(here);
        await ShouldBeRefusedAsync(there, token);
        var again = await SignOutAsync(there);

        again.Should().Be(first);
        await ShouldBeRefusedAsync(here, token);
    }

    [Fact]
    public async Task ALaterSignOut_MovesTheTimeForward()
    {
        var ahead = new ManualTimeProvider();
        ahead.Advance(HostNow.AddMinutes(3) - ahead.GetUtcNow());
        await using var later = fixture.Factory.WithWebHostBuilder(builder => builder.ConfigureServices(
            services => services.AddSingleton<TimeProvider>(ahead)));
        using var client = fixture.Factory.CreateClient();
        using var other = later.CreateClient();
        var token = TestTokenFactory.CreateTokenIssuedAt(HostNow.AddMinutes(2), _user);
        await SignOutAsync(client);
        (await StatusAsync(client, token)).Should().Be(HttpStatusCode.OK);

        var moved = await SignOutAsync(other);

        moved.Should().BeCloseTo(ahead.GetUtcNow(), TimeSpan.FromMilliseconds(1));
        await ShouldBeRefusedAsync(client, token);
    }

    [Fact]
    public async Task ConcurrentSignOuts_AllSucceed()
    {
        using var client = fixture.Factory.CreateClient();

        var responses = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => PostAsync(client, AdminToken(), new { subject = _user, reason = "x" })));

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.OK);
        await ShouldBeRefusedAsync(client, TestTokenFactory.CreatePlatformAdminToken(_user));
    }

    [Fact]
    public async Task MachinesAreNotAffected()
    {
        using var client = fixture.Factory.CreateClient();
        using var response = await PostAsync(client, AdminToken(), new { subject = "gateway", reason = "x" });
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/internal/v1/validate-key")
        {
            Content = JsonContent.Create(new { apiKey = "nope", requiredScopes = Array.Empty<string>() }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestTokenFactory.CreateKeyValidatorToken());
        using var validated = await client.SendAsync(request);

        validated.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SignOut_IsAuditedInThePlatform()
    {
        using var client = fixture.Factory.CreateClient();
        var revokedBefore = await SignOutAsync(client, "account taken over");

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var handler = scope.ServiceProvider.GetRequiredService<IRecordAuditEntryHandler>();
        var messages = await db.OutboxMessages.AsNoTracking().Where(m => m.AggregateId == _user).ToListAsync();
        foreach (var message in messages)
            (await handler.HandleAsync(OutboxRelay.ToEnvelope(message))).IsSuccess.Should().BeTrue();

        var entry = (await db.AuditEntries.AsNoTracking().Where(e => e.ResourceId == _user).ToListAsync())
            .Should().ContainSingle().Subject;
        (entry.TenantId, entry.Action, entry.ResourceType, entry.ActorId, entry.Reason)
            .Should().Be(("platform", "USER_SIGNED_OUT", "User", _admin, "account taken over"));
        using var after = JsonDocument.Parse(entry.SnapshotAfter!);
        after.RootElement.GetProperty("revokedBefore").GetDateTimeOffset()
            .Should().BeCloseTo(revokedBefore, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task LaterUse_IsRecordedAsSignedOut()
    {
        using var client = fixture.Factory.CreateClient();
        await SignOutAsync(client);

        await ShouldBeRefusedAsync(client, TestTokenFactory.CreatePlatformAdminToken(_user));

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
        var recorded = await scope.ServiceProvider.GetRequiredService<AppDbContext>().SecurityEvents.AsNoTracking()
            .Where(e => e.Subject == _user)
            .ToListAsync();
        recorded.Should().ContainSingle().Which
            .Should().Match<ApiKeyManagement.Audit.Domain.SecurityEventRecord>(
                e => e.Type == "TOKEN_REJECTED" && e.Reason == "signed_out");
    }

    [Fact]
    public async Task TheRecord_IsKeptFor365Days()
    {
        using var client = fixture.Factory.CreateClient();
        await SignOutAsync(client);
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var old = $"{_user}-old";
        var kept = HostNow.AddDays(-365).AddHours(1);
        var gone = HostNow.AddDays(-365).AddHours(-1);
        var stillNeeded = HostNow.AddDays(-365).AddSeconds(-61);
        await db.Database.ExecuteSqlAsync(
            $"""INSERT INTO "SignedOutUsers" ("Subject", "RevokedBefore") VALUES ({old}, {gone}), ({old + "x"}, {kept}), ({old + "y"}, {stillNeeded})""");

        await scope.ServiceProvider.GetRequiredService<DataRetention>().PurgeAsync();

        var left = await db.Database
            .SqlQuery<string>($"""SELECT "Subject" AS "Value" FROM "SignedOutUsers" """)
            .ToListAsync();
        left.Should().Contain([_user, old + "x", old + "y"]).And.NotContain(old);
    }

    private string AdminToken(string role = "PlatformAdmin")
        => role == "PlatformAdmin"
            ? TestTokenFactory.CreatePlatformAdminToken(_admin)
            : TestTokenFactory.CreateSecurityAdminToken(_admin);

    private async Task<DateTimeOffset> SignOutAsync(HttpClient client, string reason = "test")
    {
        using var response = await PostAsync(client, AdminToken(), new { subject = _user, reason });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        return body.RootElement.GetProperty("revokedBefore").GetDateTimeOffset();
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string token, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, SignOut) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Read);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return await client.SendAsync(request);
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string token)
    {
        using var response = await GetAsync(client, token);
        return response.StatusCode;
    }

    private static async Task ShouldBeRefusedAsync(HttpClient client, string token)
    {
        using var response = await GetAsync(client, token);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("errorCode").GetString().Should().Be("TOKEN_REVOKED");
    }
}
