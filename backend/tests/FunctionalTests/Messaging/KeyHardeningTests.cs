using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.CompleteGracePeriod;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.ExpireKey;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Key lifecycle hardening that no .feature scenario exercises.</summary>
[Collection(MessagingTestGroup.Name)]
public class KeyHardeningTests(MessagingFixture fixture)
{
    private static readonly string[] Allowlist = ["203.0.113.0/24"];

    [Fact]
    public async Task Rotation_CopiesTheAllowlistAndRateLimitToTheNewKey()
    {
        var seed = await SeedAsync();
        using var client = PlatformClient();
        var key = await CreateKeyAsync(client, seed);
        var limit = new { quotaLimit = 5, quotaPeriod = "PT1M", rateLimit = 2, burstLimit = 3 };
        await ShouldSucceedAsync(client.PutAsJsonAsync(
            $"{seed.KeyUrl(key.Id)}/policy/ip-allowlist", new { ipAllowlist = Allowlist }));
        await ShouldSucceedAsync(client.PutAsJsonAsync($"{seed.KeyUrl(key.Id)}/policy/rate-limit", limit));

        using var rotated = await ReadAsync(client.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/rotate", new { }));
        var successor = rotated.RootElement.GetProperty("newKey").GetProperty("keyId").GetGuid();

        using var policy = await ReadAsync(client.GetAsync($"{seed.KeyUrl(successor)}/policy"));
        policy.RootElement.GetProperty("ipAllowlist").EnumerateArray().Select(e => e.GetString())
            .Should().Equal(Allowlist);
        var copied = policy.RootElement.GetProperty("rateLimitConfig");
        copied.GetProperty("quotaLimit").GetInt32().Should().Be(5);
        copied.GetProperty("quotaPeriod").GetString().Should().Be("PT1M");
        copied.GetProperty("rateLimit").GetInt32().Should().Be(2);
        copied.GetProperty("burstLimit").GetInt32().Should().Be(3);
    }

    [Fact]
    public async Task Rotation_OfAKeyWithoutAPolicy_IsRefused()
    {
        var seed = await SeedAsync();
        using var client = PlatformClient();
        var key = await CreateKeyAsync(client, seed);
        await WithDbAsync(db => db.AccessPolicies.Where(p => p.KeyId == key.Id).ExecuteDeleteAsync());

        var response = await client.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/rotate", new { });

        await ShouldFailAsync(response, HttpStatusCode.Conflict, "POLICY_NOT_FOUND");
        await WithDbAsync(async db => (await db.ApiKeys.CountAsync(k => k.TenantId == seed.TenantId))
            .Should().Be(1));
    }

    [Theory]
    [InlineData("unknown-grant", HttpStatusCode.UnprocessableEntity, "GRANT_NOT_FOUND")]
    [InlineData("requested-grant", HttpStatusCode.Conflict, "GRANT_NOT_ACTIVE")]
    [InlineData("public-key", HttpStatusCode.BadRequest, "VALIDATION_ERROR:public_key_unexpected")]
    [InlineData("tenant-gone", HttpStatusCode.NotFound, "TENANT_NOT_FOUND")]
    public async Task Rotation_IsRefused_WhenWhatItReliesOnDoesNotHold(
        string flaw, HttpStatusCode status, string errorCode)
    {
        var seed = await SeedAsync();
        using var client = PlatformClient();
        var key = await CreateKeyAsync(client, seed);
        var grantId = flaw == "unknown-grant" ? Guid.NewGuid() : (Guid?)null;
        if (flaw == "requested-grant")
        {
            using var scope = fixture.Factory.Services.CreateScope();
            var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = seed.TenantId };
            var provider = ctx.AddSeedTeam("provider", "p-" + seed.TenantId, "provider-admin");
            var consumer = ctx.AddSeedTeam("consumer", seed.ConsumerId, "consumer-admin");
            grantId = ctx.AddSeedGrant(provider, consumer, seed.Scope, AccessGrantStatus.Requested).Id;
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
        }

        if (flaw == "tenant-gone")
            await WithDbAsync(db => db.Tenants.Where(t => t.Id == seed.TenantId).ExecuteDeleteAsync());

        var response = await client.PostAsJsonAsync(
            $"{seed.KeyUrl(key.Id)}/rotate", new { grantId, publicKey = flaw == "public-key" ? "x" : null });

        await ShouldFailAsync(response, status, errorCode);
    }

    [Theory]
    [InlineData(null, "P7D", HttpStatusCode.OK)]
    [InlineData(null, "P7DT1S", HttpStatusCode.BadRequest)]
    [InlineData(30, "P30D", HttpStatusCode.OK)]
    [InlineData(30, "P31D", HttpStatusCode.BadRequest)]
    public async Task Rotation_IsBoundedByTheConfiguredMaximumGracePeriod(
        int? configured, string gracePeriod, HttpStatusCode expected)
    {
        await ResetSettingsAsync();
        var seed = await SeedAsync();
        using var client = PlatformClient();
        try
        {
            if (configured is { } days)
                await ShouldSucceedAsync(client.PutAsJsonAsync(SettingsUrl, Settings("0", maxGrace: days)));
            var key = await CreateKeyAsync(client, seed);

            using var response = await client.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/rotate", new { gracePeriod });

            if (expected == HttpStatusCode.OK)
                response.StatusCode.Should().Be(expected);
            else
                await ShouldFailAsync(response, expected, "VALIDATION_ERROR:grace_period_invalid");
        }
        finally
        {
            await ResetSettingsAsync();
        }
    }

    [Fact]
    public async Task ARotatingKey_CanBeSuspended_AndResumesTheSameRotation()
    {
        var seed = await SeedAsync();
        using var client = PlatformClient();
        var key = await CreateKeyAsync(client, seed);
        using var rotated = await ReadAsync(client.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/rotate", new { }));
        var successor = rotated.RootElement.GetProperty("newKey").GetProperty("keyId").GetGuid();
        var deadline = rotated.RootElement.GetProperty("oldKey").GetProperty("graceDeadline").GetDateTimeOffset();

        await ShouldSucceedAsync(client.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/suspend", new { reason = "leak?" }));

        (await ValidateAsync(seed, key)).Should().Be("KEY_INACTIVE");
        using (var again = await client.PostAsJsonAsync($"{seed.KeyUrl(successor)}/rotate", new { }))
            await ShouldFailAsync(again, HttpStatusCode.Conflict, "ROTATION_IN_PROGRESS");

        await ShouldSucceedAsync(client.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/resume", new { }));

        using var detail = await ReadAsync(client.GetAsync(seed.KeyUrl(key.Id)));
        detail.RootElement.GetProperty("lifecycleStatus").GetString().Should().Be("Rotating");
        detail.RootElement.GetProperty("graceDeadline").GetDateTimeOffset()
            .Should().BeCloseTo(deadline, TimeSpan.FromMilliseconds(1));
        (await ValidateAsync(seed, key)).Should().BeNull();
        (await PayloadAsync("KeySuspended", key.Id)).GetProperty("previousStatus").GetString().Should().Be("Rotating");
        (await PayloadAsync("KeyResumed", key.Id)).GetProperty("status").GetString().Should().Be("Rotating");
    }

    [Fact]
    public async Task AGracePeriodThatEndsWhileSuspended_StillRevokesTheOldKey()
    {
        var seed = await SeedAsync();
        using var client = PlatformClient();
        var key = await CreateKeyAsync(client, seed);
        await ShouldSucceedAsync(client.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/rotate", new { }));
        await ShouldSucceedAsync(client.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/suspend", new { reason = "leak?" }));
        await WithDbAsync(db => db.ApiKeys.Where(k => k.Id == key.Id).ExecuteUpdateAsync(
            set => set.SetProperty(k => k.GraceDeadline, DateTimeOffset.UtcNow.AddDays(-1))));

        using (var scope = fixture.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ICompleteGracePeriodScanHandler>().HandleAsync();

        using var detail = await ReadAsync(client.GetAsync(seed.KeyUrl(key.Id)));
        detail.RootElement.GetProperty("lifecycleStatus").GetString().Should().Be("Revoked");
        (await PayloadAsync("KeyGracePeriodExpired", key.Id)).GetProperty("previousStatus").GetString()
            .Should().Be("Suspended");
    }

    [Fact]
    public async Task ASuspendedTenantsKeys_AreRefused_UntilItIsReactivatedOrTheSettingIsOff()
    {
        await ResetSettingsAsync();
        var seed = await SeedAsync();
        using var client = PlatformClient();
        var key = await CreateKeyAsync(client, seed);
        var tenantUrl = $"/api/v1/admin/tenants/{seed.TenantId}";
        try
        {
            await ShouldSucceedAsync(client.PostAsJsonAsync($"{tenantUrl}/suspend", new { reason = "unpaid" }));

            using (var gateway = Client(TestTokenFactory.CreateKeyValidatorToken()))
            using (var refused = await ReadAsync(gateway.PostAsJsonAsync(
                       "/api/internal/v1/validate-key",
                       new { apiKey = key.Raw, sourceIp = "203.0.113.9", requestedScope = seed.Scope, environment = "Production" })))
            {
                refused.RootElement.GetProperty("errorCode").GetString().Should().Be("TENANT_SUSPENDED");
                refused.RootElement.GetProperty("httpStatusHint").GetInt32().Should().Be(403);
            }

            (await RecordedAttemptsAsync(key.Id)).Should().Be(0, "the key did nothing wrong");
            using (var rotate = await client.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/rotate", new { }))
                await ShouldFailAsync(rotate, HttpStatusCode.Forbidden, "TENANT_SUSPENDED");

            await ShouldSucceedAsync(client.PutAsJsonAsync(SettingsUrl, Settings("0", blocks: false)));
            (await ValidateAsync(seed, key)).Should().BeNull();

            await ResetSettingsAsync();
            (await ValidateAsync(seed, key)).Should().Be("TENANT_SUSPENDED");
            await ShouldSucceedAsync(client.PostAsJsonAsync($"{tenantUrl}/reactivate", new { }));
            (await ValidateAsync(seed, key)).Should().BeNull();
            (await RecordedAttemptsAsync(key.Id)).Should().BeGreaterThan(0);
        }
        finally
        {
            await ResetSettingsAsync();
        }
    }

    [Fact]
    public async Task AKeyWhoseTenantIsMissing_IsRefused()
    {
        var seed = await SeedAsync();
        using var client = PlatformClient();
        var key = await CreateKeyAsync(client, seed);
        await WithDbAsync(db => db.Tenants.Where(t => t.Id == seed.TenantId).ExecuteDeleteAsync());

        (await ValidateAsync(seed, key)).Should().Be("TENANT_SUSPENDED");
    }

    [Fact]
    public async Task Rotation_NeedsTheConsumerToStillExist()
    {
        var seed = await SeedAsync();
        using var client = PlatformClient();
        var key = await CreateKeyAsync(client, seed);
        await WithDbAsync(db => db.Consumers.Where(c => c.Id == seed.ConsumerId).ExecuteDeleteAsync());

        using var response = await client.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/rotate", new { });

        await ShouldFailAsync(response, HttpStatusCode.NotFound, "CONSUMER_NOT_FOUND");
    }

    [Fact]
    public async Task ReclaimingAScope_DisablesIt_UntilItIsOpenedToEveryoneOrAssignedAgain()
    {
        var seed = await SeedAsync();
        var teamId = await OwnScopeAsync(seed);
        using var client = PlatformClient();
        var key = await CreateKeyAsync(client, seed);
        var scopeUrl = $"/api/v1/admin/scopes/{seed.Scope}";
        var reclaim = new { teamId = (Guid?)null };

        using (var inUse = await client.PutAsJsonAsync($"{scopeUrl}/owner", reclaim))
        {
            using var problem = JsonDocument.Parse(await inUse.Content.ReadAsStringAsync());
            await ShouldFailAsync(inUse, HttpStatusCode.Conflict, "SCOPE_IN_USE");
            problem.RootElement.GetProperty("affectedKeys").GetInt32().Should().Be(1);
            problem.RootElement.GetProperty("affectedTenants").GetInt32().Should().Be(1);
        }

        using (var reclaimed = await ReadAsync(client.PutAsJsonAsync(
                   $"{scopeUrl}/owner", new { teamId = (Guid?)null, force = true })))
        {
            reclaimed.RootElement.GetProperty("status").GetString().Should().Be("Disabled");
            reclaimed.RootElement.GetProperty("ownerTeamId").ValueKind.Should().Be(JsonValueKind.Null);
        }

        (await SelectableScopesAsync(client)).Should().NotContain(seed.Scope);
        using (var create = await client.PostAsJsonAsync(
                   $"/api/v1/tenants/{seed.TenantId}/consumers/{seed.ConsumerId}/keys",
                   new
                   {
                       name = "second",
                       environment = "Production",
                       scopes = new[] { seed.Scope },
                       expiresAt = DateTimeOffset.UtcNow.AddDays(30),
                   }))
            await ShouldFailAsync(create, HttpStatusCode.UnprocessableEntity, "SCOPE_NOT_FOUND");
        using (var rotate = await client.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/rotate", new { }))
            await ShouldFailAsync(rotate, HttpStatusCode.UnprocessableEntity, "SCOPE_NOT_FOUND");
        (await ValidateAsync(seed, key)).Should().BeNull("existing keys keep working");
        using (var reject = await client.PostAsJsonAsync($"{scopeUrl}/reject", new { reason = "x" }))
            await ShouldFailAsync(reject, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");

        await SyncConfiguredScopeAsync(seed.Scope);
        await ShouldBeDisabledAsync(seed.Scope);

        using (var reopened = await ReadAsync(client.PostAsync($"{scopeUrl}/approve", content: null)))
        {
            reopened.RootElement.GetProperty("status").GetString().Should().Be("Approved");
            reopened.RootElement.GetProperty("ownerTeamId").ValueKind.Should().Be(JsonValueKind.Null);
        }

        (await SelectableScopesAsync(client)).Should().Contain(seed.Scope);
        (await ValidateAsync(seed, key)).Should().BeNull("reopening keeps the signature requirement");
        (await PayloadAsync("ScopeReopened", seed.Scope)).GetProperty("requiresSignature").GetBoolean()
            .Should().BeFalse();

        await ShouldSucceedAsync(client.PutAsJsonAsync($"{scopeUrl}/owner", new { teamId, force = true }));
        await ShouldSucceedAsync(client.PutAsJsonAsync(
            $"{scopeUrl}/owner", new { teamId = (Guid?)null, force = true }));
        await ShouldBeDisabledAsync(seed.Scope);
        using var assigned = await ReadAsync(client.PutAsJsonAsync($"{scopeUrl}/owner", new { teamId, force = true }));
        assigned.RootElement.GetProperty("status").GetString().Should().Be("Approved");
    }

    [Fact]
    public async Task AScopeNobodyOwns_CanBeDisabledTheSameWay()
    {
        var seed = await SeedAsync();
        using var client = PlatformClient();
        var key = await CreateKeyAsync(client, seed);
        var ownerUrl = $"/api/v1/admin/scopes/{seed.Scope}/owner";

        using (var inUse = await client.PutAsJsonAsync(ownerUrl, new { teamId = (Guid?)null }))
            await ShouldFailAsync(inUse, HttpStatusCode.Conflict, "SCOPE_IN_USE");
        for (var i = 0; i < 2; i++)
        {
            using var disabled = await ReadAsync(client.PutAsJsonAsync(
                ownerUrl, new { teamId = (Guid?)null, force = true }));
            disabled.RootElement.GetProperty("status").GetString().Should().Be("Disabled");
        }

        await ShouldBeDisabledAsync(seed.Scope);
        (await ValidateAsync(seed, key)).Should().BeNull("existing keys keep working");
        // 重複停用不再產生事件（PayloadAsync 要求恰好一筆）。
        (await PayloadAsync("ScopeDisabled", seed.Scope)).GetProperty("tenantId").GetString().Should().Be("platform");
    }

    private async Task<Guid> OwnScopeAsync(Seed seed)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = seed.TenantId };
        // 金鑰持有者就是擁有團隊的 consumer，建立時不需要授權。
        var team = ctx.AddSeedTeam("holder", seed.ConsumerId, "admin-1");
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.ScopeRegistryEntries.SingleAsync(s => s.ScopeName == seed.Scope)).OwnerTeamId = team.Id;
        await db.SaveChangesAsync();

        return team.Id;
    }

    private static async Task<IReadOnlyList<string?>> SelectableScopesAsync(HttpClient client)
    {
        using var body = await ReadAsync(client.GetAsync("/api/v1/scopes"));

        return body.RootElement.GetProperty("data").EnumerateArray()
            .Select(s => s.GetProperty("name").GetString()).ToList();
    }

    private async Task SyncConfiguredScopeAsync(string name)
        => await WithDbAsync(db => new ScopeRegistrySync(
            db, Options.Create(new ScopeRegistryOptions { Scopes = [name] }),
            NullLogger<ScopeRegistrySync>.Instance).RunAsync());

    private Task ShouldBeDisabledAsync(string scope)
        => WithDbAsync(async db => (await db.ScopeRegistryEntries.AsNoTracking()
            .SingleAsync(s => s.ScopeName == scope)).Status.ToString().Should().Be("Disabled"));

    private async Task<long> RecordedAttemptsAsync(Guid keyId)
    {
        await fixture.Factory.Services.FlushTelemetryAsync();
        using var scope = fixture.Factory.Services.CreateScope();
        var counts = await scope.ServiceProvider.GetRequiredService<IUsageMetricsStore>().CountAsync(
            [keyId], DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1));

        return counts.Sum(c => c.Total);
    }

    /// <returns>The error code, or null when the key is accepted.</returns>
    private async Task<string?> ValidateAsync(Seed seed, CreatedKey key)
    {
        using var gateway = Client(TestTokenFactory.CreateKeyValidatorToken());
        using var body = await ReadAsync(gateway.PostAsJsonAsync(
            "/api/internal/v1/validate-key",
            new { apiKey = key.Raw, sourceIp = "203.0.113.9", requestedScope = seed.Scope, environment = "Production" }));

        return body.RootElement.GetProperty("valid").GetBoolean()
            ? null
            : body.RootElement.GetProperty("errorCode").GetString();
    }

    private Task<JsonElement> PayloadAsync(string eventType, Guid aggregateId)
        => PayloadAsync(eventType, aggregateId.ToString());

    private async Task<JsonElement> PayloadAsync(string eventType, string aggregateId)
    {
        var payload = "";
        await WithDbAsync(async db => payload = (await db.OutboxMessages.SingleAsync(
            m => m.EventType == eventType && m.AggregateId == aggregateId)).Payload);
        using var document = JsonDocument.Parse(payload);

        return document.RootElement.Clone();
    }

    private const string SettingsUrl = "/api/v1/admin/settings";

    [Fact]
    public async Task Settings_HaveDefaults_UntilAPlatformAdminReplacesThem()
    {
        await ResetSettingsAsync();
        using var security = Client(TestTokenFactory.CreateSecurityAdminToken());
        using var platform = PlatformClient();
        try
        {
            using var initial = await ReadAsync(security.GetAsync(SettingsUrl));
            var root = initial.RootElement;
            root.GetProperty("maxGracePeriodDays").GetInt32().Should().Be(7);
            root.GetProperty("suspendedTenantBlocksKeys").GetBoolean().Should().BeTrue();
            root.GetProperty("securityEventRetentionDays").GetInt32().Should().Be(185);
            root.GetProperty("managementRequestsPerMinute").GetInt32().Should().Be(300);
            root.GetProperty("heavyOperationsPerMinute").GetInt32().Should().Be(30);
            root.GetProperty("anonymousRequestsPerMinute").GetInt32().Should().Be(60);
            root.GetProperty("version").GetString().Should().Be("0");
            root.GetProperty("updatedAt").ValueKind.Should().Be(JsonValueKind.Null);
            root.GetProperty("updatedBy").ValueKind.Should().Be(JsonValueKind.Null);

            using var saved = await ReadAsync(platform.PutAsJsonAsync(SettingsUrl, Settings("0", maxGrace: 30)));
            saved.RootElement.GetProperty("maxGracePeriodDays").GetInt32().Should().Be(30);
            saved.RootElement.GetProperty("updatedBy").GetString().Should().Be("platform-admin-1");
            var version = saved.RootElement.GetProperty("version").GetString();
            version.Should().NotBe("0");

            using var same = await ReadAsync(platform.PutAsJsonAsync(SettingsUrl, Settings(version, maxGrace: 30)));
            same.RootElement.GetProperty("version").GetString().Should().Be(version, "nothing changed");

            using var stale = await platform.PutAsJsonAsync(SettingsUrl, Settings("0", maxGrace: 60));
            await ShouldFailAsync(stale, HttpStatusCode.Conflict, "CONFLICT");

            using var again = await ReadAsync(platform.PutAsJsonAsync(SettingsUrl, Settings(version, maxGrace: 60)));
            using var current = await ReadAsync(security.GetAsync(SettingsUrl));
            current.RootElement.GetProperty("maxGracePeriodDays").GetInt32().Should().Be(60);
            current.RootElement.GetProperty("version").GetString()
                .Should().Be(again.RootElement.GetProperty("version").GetString()).And.NotBe(version);

            await WithDbAsync(async db =>
            {
                var messages = await db.OutboxMessages
                    .Where(m => m.EventType == "PlatformSettingsChanged").OrderBy(m => m.Sequence).ToListAsync();
                var last = messages[^1];
                last.TenantId.Should().Be("platform");
                using var payload = JsonDocument.Parse(last.Payload);
                payload.RootElement.GetProperty("before").GetProperty("maxGracePeriodDays").GetInt32().Should().Be(30);
                payload.RootElement.GetProperty("after").GetProperty("maxGracePeriodDays").GetInt32().Should().Be(60);
            });
        }
        finally
        {
            await ResetSettingsAsync();
        }
    }

    [Theory]
    [InlineData("maxGracePeriodDays", null)]
    [InlineData("suspendedTenantBlocksKeys", null)]
    [InlineData("securityEventRetentionDays", null)]
    [InlineData("managementRequestsPerMinute", null)]
    [InlineData("heavyOperationsPerMinute", null)]
    [InlineData("anonymousRequestsPerMinute", null)]
    [InlineData("version", null)]
    [InlineData("maxGracePeriodDays", 0)]
    [InlineData("maxGracePeriodDays", 366)]
    [InlineData("securityEventRetentionDays", 6)]
    [InlineData("securityEventRetentionDays", 366)]
    [InlineData("managementRequestsPerMinute", 59)]
    [InlineData("managementRequestsPerMinute", 10001)]
    [InlineData("heavyOperationsPerMinute", 4)]
    [InlineData("heavyOperationsPerMinute", 1001)]
    [InlineData("anonymousRequestsPerMinute", 9)]
    [InlineData("anonymousRequestsPerMinute", 10001)]
    public async Task Settings_RejectMissingOrOutOfRangeValues(string field, int? value)
    {
        using var platform = PlatformClient();
        // 只有一個欄位有問題，其餘都可接受。
        var body = JsonSerializer.SerializeToNode(Settings("0"))!.AsObject();
        if (value is null)
            body.Remove(field);
        else
            body[field] = value.Value;

        using var response = await platform.PutAsJsonAsync(SettingsUrl, body);

        await ShouldFailAsync(response, HttpStatusCode.BadRequest, "VALIDATION_ERROR:settings_invalid");
    }

    [Theory]
    [InlineData(60, 5, 10)]
    [InlineData(10000, 1000, 10000)]
    public async Task Settings_AcceptTheLimitsOfEachRange(int management, int heavy, int anonymous)
    {
        await ResetSettingsAsync();
        using var platform = PlatformClient();
        try
        {
            using var saved = await ReadAsync(platform.PutAsJsonAsync(SettingsUrl, new
            {
                maxGracePeriodDays = 7,
                suspendedTenantBlocksKeys = true,
                securityEventRetentionDays = 90,
                auditRetentionDays = 1095,
                managementRequestsPerMinute = management,
                heavyOperationsPerMinute = heavy,
                anonymousRequestsPerMinute = anonymous,
                maxKeyValidityDaysProduction = 365,
                maxKeyValidityDaysSandbox = 365,
                keyExpiryNoticeDays = 30,
                unusedKeyNoticeDays = 90,
                suspendUnusedKeys = false,
                version = "0",
            }));

            saved.RootElement.GetProperty("managementRequestsPerMinute").GetInt32().Should().Be(management);
            saved.RootElement.GetProperty("heavyOperationsPerMinute").GetInt32().Should().Be(heavy);
            saved.RootElement.GetProperty("anonymousRequestsPerMinute").GetInt32().Should().Be(anonymous);
        }
        finally
        {
            await ResetSettingsAsync();
        }
    }

    [Fact]
    public async Task Settings_AreClosedToOtherRoles()
    {
        using var security = Client(TestTokenFactory.CreateSecurityAdminToken());
        using var tenantAdmin = Client(TestTokenFactory.CreateTenantAdminToken());

        (await security.PutAsJsonAsync(SettingsUrl, Settings("0"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await tenantAdmin.GetAsync(SettingsUrl)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("SecurityAdmin")]
    [InlineData("PlatformAdmin")]
    public async Task ASecurityLevelSuspension_TakesOverATenantsOwnSuspension(string role)
    {
        var seed = await SeedAsync();
        using var platform = PlatformClient();
        using var tenantAdmin = Client(TestTokenFactory.CreateTenantAdminToken(tenantId: seed.TenantId));
        using var security = role == "SecurityAdmin"
            ? Client(TestTokenFactory.CreateSecurityAdminToken())
            : PlatformClient();
        var key = await CreateKeyAsync(platform, seed);
        var suspendUrl = $"{seed.KeyUrl(key.Id)}/suspend";
        var resumeUrl = $"{seed.KeyUrl(key.Id)}/resume";

        // 租戶自己下的暫停，租戶自己解得開。
        await ShouldSucceedAsync(tenantAdmin.PostAsJsonAsync(suspendUrl, new { reason = "maintenance" }));
        await ShouldSucceedAsync(tenantAdmin.PostAsync(resumeUrl, null));

        await ShouldSucceedAsync(tenantAdmin.PostAsJsonAsync(suspendUrl, new { reason = "maintenance" }));
        await ShouldFailAsync(
            await tenantAdmin.PostAsJsonAsync(suspendUrl, new { reason = "again" }),
            HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");

        await ShouldSucceedAsync(security.PostAsJsonAsync(suspendUrl, new { reason = "leak suspected" }));

        var upgrade = await LastPayloadAsync("KeySuspended", key.Id);
        upgrade.GetProperty("bySecurity").GetBoolean().Should().BeTrue();
        upgrade.GetProperty("previousStatus").GetString().Should().Be("Suspended");
        await ShouldFailAsync(
            await tenantAdmin.PostAsync(resumeUrl, null),
            HttpStatusCode.Forbidden, "RESUME_REQUIRES_SECURITY_ADMIN");
        foreach (var client in new[] { security, tenantAdmin })
        {
            await ShouldFailAsync(
                await client.PostAsJsonAsync(suspendUrl, new { reason = "again" }),
                HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
        }

        await ShouldSucceedAsync(security.PostAsync(resumeUrl, null));
        (await ValidateAsync(seed, key)).Should().BeNull();
    }

    [Fact]
    public async Task UpgradingASuspensionMidRotation_StillResumesToRotating()
    {
        var seed = await SeedAsync();
        using var platform = PlatformClient();
        using var tenantAdmin = Client(TestTokenFactory.CreateTenantAdminToken(tenantId: seed.TenantId));
        using var security = Client(TestTokenFactory.CreateSecurityAdminToken());
        var key = await CreateKeyAsync(platform, seed);
        await ShouldSucceedAsync(platform.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/rotate", new { }));
        await ShouldSucceedAsync(tenantAdmin.PostAsJsonAsync(
            $"{seed.KeyUrl(key.Id)}/suspend", new { reason = "maintenance" }));
        (await LastPayloadAsync("KeySuspended", key.Id)).GetProperty("bySecurity").GetBoolean().Should().BeFalse();

        await ShouldSucceedAsync(security.PostAsJsonAsync(
            $"{seed.KeyUrl(key.Id)}/suspend", new { reason = "leak suspected" }));

        using var resumed = await ReadAsync(security.PostAsync($"{seed.KeyUrl(key.Id)}/resume", null));
        resumed.RootElement.GetProperty("lifecycleStatus").GetString().Should().Be("Rotating");
    }

    [Fact]
    public async Task KeyQueries_SayWhetherTheSuspensionIsSecurityLevel()
    {
        var seed = await SeedAsync();
        using var platform = PlatformClient();
        using var tenantAdmin = Client(TestTokenFactory.CreateTenantAdminToken(tenantId: seed.TenantId));
        var key = await CreateKeyAsync(platform, seed);
        (await SuspendedBySecurityAsync(platform, seed, key.Id)).Should().AllBeEquivalentTo(false);

        await ShouldSucceedAsync(tenantAdmin.PostAsJsonAsync(
            $"{seed.KeyUrl(key.Id)}/suspend", new { reason = "maintenance" }));
        (await SuspendedBySecurityAsync(platform, seed, key.Id)).Should().AllBeEquivalentTo(false);

        await ShouldSucceedAsync(platform.PostAsJsonAsync(
            $"{seed.KeyUrl(key.Id)}/suspend", new { reason = "leak suspected" }));
        (await SuspendedBySecurityAsync(platform, seed, key.Id)).Should().AllBeEquivalentTo(true);

        await ShouldSucceedAsync(platform.PostAsync($"{seed.KeyUrl(key.Id)}/resume", null));
        (await SuspendedBySecurityAsync(platform, seed, key.Id)).Should().AllBeEquivalentTo(false);
    }

    [Theory]
    [InlineData("revoke")]
    [InlineData("expiry")]
    [InlineData("grace period")]
    public async Task ASecurityLevelSuspension_IsForgottenOnceTheKeyIsDead(string ending)
    {
        var seed = await SeedAsync();
        using var platform = PlatformClient();
        using var tenantAdmin = Client(TestTokenFactory.CreateTenantAdminToken(tenantId: seed.TenantId));
        var key = await CreateKeyAsync(platform, seed);
        if (ending == "grace period")
            await ShouldSucceedAsync(platform.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/rotate", new { }));
        await ShouldSucceedAsync(platform.PostAsJsonAsync(
            $"{seed.KeyUrl(key.Id)}/suspend", new { reason = "leak suspected" }));
        // 主機的時鐘凍結在啟動那一刻：以真實時間倒推，啟動超過一分鐘後就不算過去。
        var past = fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().AddMinutes(-1);
        var row = (AppDbContext db) => db.ApiKeys.Where(k => k.Id == key.Id);

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            switch (ending)
            {
                case "revoke":
                    // 撤銷只會讓金鑰更不可用，租戶管理員可以做。
                    await ShouldSucceedAsync(tenantAdmin.PostAsJsonAsync(
                        $"{seed.KeyUrl(key.Id)}/revoke", new { reason = "retired" }));
                    break;
                case "expiry":
                    await WithDbAsync(db => row(db).ExecuteUpdateAsync(set => set.SetProperty(k => k.ExpiresAt, past)));
                    await scope.ServiceProvider.GetRequiredService<IExpireKeyScanHandler>().HandleAsync();
                    break;
                default:
                    await WithDbAsync(db => row(db).ExecuteUpdateAsync(
                        set => set.SetProperty(k => k.GraceDeadline, past)));
                    await scope.ServiceProvider.GetRequiredService<ICompleteGracePeriodScanHandler>().HandleAsync();
                    break;
            }
        }

        await WithDbAsync(async db =>
        {
            var dead = await row(db).AsNoTracking().SingleAsync();
            dead.Status.Should().BeOneOf(ApiKeyStatus.Revoked, ApiKeyStatus.Expired);
            dead.SuspendedBySecurity.Should().BeFalse();
        });
    }

    // 暫停分級只擋恢復；這裡守住其他會改金鑰狀態的路徑，沒有一條能把它變回可用。
    [Fact]
    public async Task ATenantAdmin_HasNoOtherWayToReviveASecurityLevelSuspension()
    {
        var seed = await SeedAsync();
        using var platform = PlatformClient();
        using var tenantAdmin = Client(TestTokenFactory.CreateTenantAdminToken(tenantId: seed.TenantId));
        var key = await CreateKeyAsync(platform, seed);
        await ShouldSucceedAsync(platform.PostAsJsonAsync(
            $"{seed.KeyUrl(key.Id)}/suspend", new { reason = "leak suspected" }));

        await ShouldFailAsync(
            await tenantAdmin.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/rotate", new { }),
            HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
        (await tenantAdmin.PostAsync($"{seed.KeyUrl(key.Id)}/unlock", null))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await ShouldSucceedAsync(platform.PostAsJsonAsync(
            $"/api/v1/admin/tenants/{seed.TenantId}/suspend", new { reason = "review" }));
        await ShouldSucceedAsync(platform.PostAsync($"/api/v1/admin/tenants/{seed.TenantId}/reactivate", null));

        await ShouldFailAsync(
            await tenantAdmin.PostAsync($"{seed.KeyUrl(key.Id)}/resume", null),
            HttpStatusCode.Forbidden, "RESUME_REQUIRES_SECURITY_ADMIN");
        (await ValidateAsync(seed, key)).Should().NotBeNull();
    }

    private static async Task<IReadOnlyList<bool>> SuspendedBySecurityAsync(HttpClient client, Seed seed, Guid keyId)
    {
        using var detail = await ReadAsync(client.GetAsync(seed.KeyUrl(keyId)));
        using var list = await ReadAsync(client.GetAsync(
            $"/api/v1/tenants/{seed.TenantId}/consumers/{seed.ConsumerId}/keys"));
        using var search = await ReadAsync(client.GetAsync($"/api/v1/tenants/{seed.TenantId}/keys"));

        return
        [
            detail.RootElement.GetProperty("suspendedBySecurity").GetBoolean(),
            list.RootElement.GetProperty("data")[0].GetProperty("suspendedBySecurity").GetBoolean(),
            search.RootElement.GetProperty("data")[0].GetProperty("suspendedBySecurity").GetBoolean(),
        ];
    }

    private async Task<JsonElement> LastPayloadAsync(string eventType, Guid keyId)
    {
        var payload = string.Empty;
        await WithDbAsync(async db => payload = (await db.OutboxMessages
            .Where(m => m.EventType == eventType && m.AggregateId == keyId.ToString())
            .OrderByDescending(m => m.Sequence)
            .FirstAsync()).Payload);
        using var document = JsonDocument.Parse(payload);

        return document.RootElement.Clone();
    }

    private static object Settings(string? version, int maxGrace = 7, bool blocks = true)
        => new
        {
            maxGracePeriodDays = maxGrace,
            suspendedTenantBlocksKeys = blocks,
            securityEventRetentionDays = 90,
            auditRetentionDays = 1095,
            managementRequestsPerMinute = 300,
            heavyOperationsPerMinute = 30,
            anonymousRequestsPerMinute = 60,
            maxKeyValidityDaysProduction = 365,
            maxKeyValidityDaysSandbox = 365,
            keyExpiryNoticeDays = 30,
            unusedKeyNoticeDays = 90,
            suspendUnusedKeys = false,
            version,
        };

    // 單列設定是整個測試資料庫共用的。
    private Task ResetSettingsAsync()
        => WithDbAsync(db => db.Database.ExecuteSqlRawAsync("""DELETE FROM "PlatformSettings" """));

    private sealed record Seed(string TenantId, string ConsumerId, string Scope)
    {
        public string KeyUrl(Guid keyId) => $"/api/v1/tenants/{TenantId}/keys/{keyId}";
    }

    private sealed record CreatedKey(Guid Id, string Raw);

    private async Task<Seed> SeedAsync()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var seed = new Seed(tenantId, "c-" + tenantId, "read:" + tenantId);
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        ctx.AddSeedTenant(tenantId);
        ctx.AddSeedConsumer(seed.ConsumerId, tenantId);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ScopeRegistryEntries.Add(new(seed.Scope));
        await db.SaveChangesAsync();

        return seed;
    }

    private static async Task<CreatedKey> CreateKeyAsync(HttpClient client, Seed seed, string name = "key")
    {
        using var body = await ReadAsync(client.PostAsJsonAsync(
            $"/api/v1/tenants/{seed.TenantId}/consumers/{seed.ConsumerId}/keys",
            new
            {
                name,
                environment = "Production",
                scopes = new[] { seed.Scope },
                expiresAt = DateTimeOffset.UtcNow.AddDays(90),
            }));

        return new CreatedKey(
            body.RootElement.GetProperty("keyId").GetGuid(), body.RootElement.GetProperty("rawKey").GetString()!);
    }

    private HttpClient PlatformClient() => Client(TestTokenFactory.CreatePlatformAdminToken());

    private HttpClient Client(string token)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    private async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static async Task<JsonDocument> ReadAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        var body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue("{0}: {1}", response.StatusCode, body);

        return JsonDocument.Parse(body);
    }

    private static async Task ShouldSucceedAsync(Task<HttpResponseMessage> request)
        => (await ReadAsync(request)).Dispose();

    private static async Task ShouldFailAsync(HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(status, body);
        using var document = JsonDocument.Parse(body);
        document.RootElement.GetProperty("errorCode").GetString().Should().Be(errorCode);
    }
}
