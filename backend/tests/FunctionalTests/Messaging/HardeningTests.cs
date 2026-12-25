using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Telemetry;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.EvaluateDetectionRules;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Bounds on tokens and detection rules.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class HardeningTests(MessagingFixture fixture)
{
    [Theory]
    [InlineData("", HttpStatusCode.Unauthorized)]
    [InlineData("   ", HttpStatusCode.Unauthorized)]
    [InlineData("200", HttpStatusCode.OK)]
    [InlineData("201", HttpStatusCode.Unauthorized)]
    public async Task ASubject_MustBePresentAndAtMost200Characters(string subject, HttpStatusCode expected)
    {
        if (int.TryParse(subject, out var length))
            subject = new string('a', length);

        (await GetScopesAsync(fixture.Factory, TestTokenFactory.CreateSecurityAdminToken(subject)))
            .Should().Be(expected);
    }

    [Theory]
    [InlineData(200, HttpStatusCode.OK)]
    [InlineData(201, HttpStatusCode.Unauthorized)]
    public async Task ASubjectFromTheIdentityProvider_IsBoundedTheSameWay(int length, HttpStatusCode expected)
    {
        await using var idp = await FakeIdentityProvider.StartAsync();
        await using var factory = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jwt:SigningKey", "");
            builder.UseSetting("Jwt:Authority", idp.Issuer);
            builder.UseSetting("Jwt:Audience", FakeIdentityProvider.Audience);
        });
        var claims = idp.Claims();
        claims["sub"] = new string('a', length);

        (await GetScopesAsync(factory, idp.Sign(claims))).Should().Be(expected);
    }

    [Theory]
    [InlineData("P30D", HttpStatusCode.Created)]
    [InlineData("P30DT1S", HttpStatusCode.BadRequest)]
    public async Task ACooldown_IsAtMost30Days(string cooldown, HttpStatusCode expected)
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestTokenFactory.CreateSecurityAdminToken());

        var response = await client.PostAsJsonAsync("/api/v1/admin/detection-rules", new
        {
            name = $"cooldown-{Guid.NewGuid():N}",
            condition = new
            {
                metric = "AUTH_FAILURE_COUNT",
                window = "PT5M",
                @operator = "GT",
                threshold = new { type = "static", value = 1000000 },
            },
            action = "Notify",
            cooldown,
        });

        response.StatusCode.Should().Be(expected);
        if (expected == HttpStatusCode.BadRequest)
            (await response.Content.ReadAsStringAsync()).Should().Contain("VALIDATION_ERROR:cooldown_not_positive");
        await DeleteRulesAsync("cooldown-");
    }

    [Fact]
    public async Task ARuleThatCannotBeEvaluated_DoesNotStopTheOthers()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AppDbContext>();
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var condition = RuleCondition.Create(new(
            "AUTH_FAILURE_COUNT", "PT5M", "GT", new("static", 0, null, null))).Value;
        // 上限以前存下的 cooldown 可能大到無法從現在時刻扣除。
        var broken = DetectionRule.Create("isolation-broken", condition, RuleAction.Notify, TimeSpan.MaxValue, now);
        var working = DetectionRule.Create(
            "isolation-working", condition, RuleAction.Notify, TimeSpan.FromMinutes(1), now);
        var keyId = Guid.NewGuid();
        db.DetectionRules.AddRange(broken, working);
        await db.SaveChangesAsync();
        try
        {
            await services.GetRequiredService<RedisUsageMetricsStore>().AppendAsync(
                [new ValidationAttempt(keyId, "tenant-isolation", "192.0.2.1", now, false)]);

            var result = await services.GetRequiredService<IEvaluateDetectionRulesHandler>().HandleAsync();

            result.Value.Errors.Should().ContainSingle();
            (await db.SecurityAlerts.AsNoTracking().Where(a => a.KeyId == keyId).Select(a => a.RuleId).ToListAsync())
                .Should().Equal(working.Id);
        }
        finally
        {
            await DeleteRulesAsync("isolation-");
        }
    }

    private async Task DeleteRulesAsync(string prefix)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().DetectionRules
            .Where(r => r.Name.StartsWith(prefix))
            .ExecuteDeleteAsync();
    }

    private static async Task<HttpStatusCode> GetScopesAsync(WebApplicationFactory<Program> factory, string token)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.GetAsync("/api/v1/scopes");

        return response.StatusCode;
    }
}
