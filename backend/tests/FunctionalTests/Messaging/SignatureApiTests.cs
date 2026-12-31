using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ApiKeyManagement.AccessPolicy.Domain;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.FunctionalTests.Signatures;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Persistence.Repositories;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.EvaluateDetectionRules;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>ADR-037 behaviour that the scenarios do not spell out: wire shapes, limits and races.</summary>
[Collection(MessagingTestGroup.Name)]
public class SignatureApiTests(MessagingFixture fixture)
{
    private const string Scope = "sign:write";
    private const string PlainScope = "sign:read";
    private const string ValidateRoute = "/api/internal/v1/validate-key";

    private sealed record Tenant(string Id, string Consumer);

    private async Task<Tenant> SeedTenantAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var tenantId = Guid.NewGuid().ToString();
        var context = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        context.AddSeedTenant(tenantId);
        context.AddSeedConsumer("c-" + tenantId, tenantId);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var (name, required) in new[] { (Scope, true), (PlainScope, false) })
        {
            if (await db.ScopeRegistryEntries.FindAsync(name) is null)
                db.ScopeRegistryEntries.Add(new ScopeRegistryEntry(name) { RequiresSignature = required });
        }

        await db.SaveChangesAsync();
        return new Tenant(tenantId, "c-" + tenantId);
    }

    private async Task<Guid> SeedSignatureKeyAsync(Tenant tenant, TestSigner signer)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var context = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenant.Id };
        var key = context.AddSeedSignatureKey(
            Guid.NewGuid().ToString("N"), signer, Scope, tenant.Consumer);
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
        return key.Id;
    }

    private static HttpClient ClientFor(WebApplicationFactory<Program> factory, string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private HttpClient Admin() => ClientFor(fixture.Factory, TestTokenFactory.CreatePlatformAdminToken());

    private static async Task<(HttpStatusCode Status, JsonElement Body)> ReadAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (response.StatusCode, body.RootElement.Clone());
    }

    private static Task<(HttpStatusCode Status, JsonElement Body)> CreateAsync(
        HttpClient client, Tenant tenant, string scope, string? credentialType, string? publicKey)
        => ReadAsync(client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenant.Id}/consumers/{tenant.Consumer}/keys",
            new
            {
                name = Guid.NewGuid().ToString("N"),
                environment = "Production",
                scopes = new[] { scope },
                expiresAt = DateTimeOffset.UtcNow.AddDays(30),
                credentialType,
                publicKey,
            }));

    private long Now => fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().ToUnixTimeSeconds();

    private object Signed(
        Guid keyId, TestSigner signer, long? created = null, string authority = "api.example.com",
        string sourceIp = "203.0.113.42", string environment = "Production")
    {
        var signed = signer.Sign(
            [("@method", "GET"), ("@authority", authority), ("@path", "/orders"), ("@query", "?")],
            TestSigner.Parameters(keyId, created ?? Now, TestSigner.NewNonce()));
        return new
        {
            signature = new
            {
                method = "GET",
                authority,
                path = "/orders",
                bodySha256 = Convert.ToBase64String(SHA256.HashData([])),
                signatureInput = signed.SignatureInput,
                signature = signed.Signature,
            },
            sourceIp,
            requestedScope = Scope,
            environment,
        };
    }

    private static async Task<string> VerdictAsync(HttpClient client, object request)
    {
        var (status, body) = await ReadAsync(client.PostAsJsonAsync(ValidateRoute, request));
        status.Should().Be(HttpStatusCode.OK, body.ToString());
        return body.GetProperty("valid").GetBoolean() ? "valid" : body.GetProperty("errorCode").GetString()!;
    }

    [Fact]
    public async Task ASuspendedTenantsSignatureKey_IsRefused_OnlyAfterTheSignatureVerifies()
    {
        var tenant = await SeedTenantAsync();
        using var signer = new TestSigner();
        using var impostor = new TestSigner();
        var keyId = await SeedSignatureKeyAsync(tenant, signer);
        using var admin = Admin();
        using var gateway = ClientFor(fixture.Factory, TestTokenFactory.CreateKeyValidatorToken());
        var suspended = await admin.PostAsJsonAsync(
            $"/api/v1/admin/tenants/{tenant.Id}/suspend", new { reason = "unpaid" });
        suspended.StatusCode.Should().Be(HttpStatusCode.OK);

        var request = Signed(keyId, signer);

        (await VerdictAsync(gateway, Signed(keyId, impostor))).Should().Be("SIGNATURE_INVALID");
        (await VerdictAsync(gateway, request)).Should().Be("TENANT_SUSPENDED");
        (await VerdictAsync(gateway, request)).Should().Be("SIGNATURE_REPLAYED", "the nonce was spent");
    }

    [Fact]
    public async Task ABearerKeyWithAPublicKey_IsRefused_RatherThanSilentlyIgnoringIt()
    {
        var tenant = await SeedTenantAsync();
        using var admin = Admin();
        using var signer = new TestSigner();

        foreach (var type in new[] { "Bearer", null })
        {
            var (status, body) = await CreateAsync(admin, tenant, PlainScope, type, signer.PublicKeyPem);

            status.Should().Be(HttpStatusCode.BadRequest, body.ToString());
            body.GetProperty("errorCode").GetString().Should().Be("VALIDATION_ERROR:public_key_unexpected");
        }
    }

    [Fact]
    public async Task KeyViews_ShowTheCredential_AndFilterByIt()
    {
        var tenant = await SeedTenantAsync();
        using var admin = Admin();
        using var signer = new TestSigner();
        var (_, bearer) = await CreateAsync(admin, tenant, PlainScope, null, null);
        var (_, signature) = await CreateAsync(admin, tenant, Scope, null, signer.PublicKeyPem);
        bearer.GetProperty("credentialType").GetString().Should().Be("Bearer");
        var keys = $"/api/v1/tenants/{tenant.Id}/keys";

        foreach (var list in new[] { keys, $"/api/v1/tenants/{tenant.Id}/consumers/{tenant.Consumer}/keys" })
        {
            var (_, page) = await ReadAsync(admin.GetAsync($"{list}?credentialType=Signature"));
            var row = page.GetProperty("data").EnumerateArray().Should().ContainSingle().Subject;
            row.GetProperty("keyId").GetGuid().Should().Be(signature.GetProperty("keyId").GetGuid());
            row.GetProperty("credentialType").GetString().Should().Be("Signature");
            row.GetProperty("algorithm").GetString().Should().Be("ecdsa-p384-sha384");
            row.GetProperty("publicKeyThumbprint").GetString().Should().Be(signer.Thumbprint);
            row.GetProperty("keyPrefix").ValueKind.Should().Be(JsonValueKind.Null);
            row.GetProperty("truncatedKey").ValueKind.Should().Be(JsonValueKind.Null);

            var (_, others) = await ReadAsync(admin.GetAsync($"{list}?credentialType=Bearer"));
            var bearerRow = others.GetProperty("data").EnumerateArray().Should().ContainSingle().Subject;
            bearerRow.GetProperty("credentialType").GetString().Should().Be("Bearer");
            bearerRow.GetProperty("algorithm").ValueKind.Should().Be(JsonValueKind.Null);
            bearerRow.GetProperty("publicKeyThumbprint").ValueKind.Should().Be(JsonValueKind.Null);
        }

        var (_, detail) = await ReadAsync(admin.GetAsync($"{keys}/{signature.GetProperty("keyId").GetGuid()}"));
        detail.GetProperty("credentialType").GetString().Should().Be("Signature");
        detail.GetProperty("publicKeyThumbprint").GetString().Should().Be(signer.Thumbprint);
        detail.GetProperty("algorithm").GetString().Should().Be("ecdsa-p384-sha384");
    }

    [Fact]
    public async Task ScopeLists_SayWhichScopesRequireASignature()
    {
        await SeedTenantAsync();
        using var admin = Admin();

        foreach (var url in new[] { "/api/v1/scopes", "/api/v1/admin/scopes?name=sign:" })
        {
            var (_, body) = await ReadAsync(admin.GetAsync(url));

            body.GetProperty("data").EnumerateArray()
                .Where(s => s.GetProperty("name").GetString()!.StartsWith("sign:", StringComparison.Ordinal))
                .Select(s => $"{s.GetProperty("name").GetString()}={s.GetProperty("requiresSignature").GetBoolean()}")
                .Should().Equal($"{PlainScope}=False", $"{Scope}=True");
        }
    }

    [Theory]
    [InlineData("""{"signature":{},"apiKey":"x"}""", "VALIDATION_ERROR:credential_ambiguous")]
    [InlineData("""{}""", "VALIDATION_ERROR:required_field_missing")]
    [InlineData("""{"signature":{}}""", "VALIDATION_ERROR:required_field_missing")]
    [InlineData(
        """{"signature":{"method":"GET","authority":"a","signatureInput":"x","signature":"x"}}""",
        "VALIDATION_ERROR:required_field_missing")]
    [InlineData(
        """{"signature":{"method":"GET","authority":"a","bodySha256":"AAAA","signatureInput":"x","signature":"x"}}""",
        "VALIDATION_ERROR:body_hash_invalid")]
    [InlineData(
        """{"signature":{"method":"GET","authority":"a","query":"a=1","bodySha256":"47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=","signatureInput":"x","signature":"x"}}""",
        "VALIDATION_ERROR:query_invalid")]
    public async Task MalformedSignatureCalls_AreTheGatewaysError(string credential, string errorCode)
    {
        using var gateway = ClientFor(fixture.Factory, TestTokenFactory.CreateKeyValidatorToken());
        var request = JsonSerializer.Deserialize<Dictionary<string, object>>(credential)!;
        request["sourceIp"] = "203.0.113.42";
        request["requestedScope"] = Scope;
        request["environment"] = "Production";

        var (status, body) = await ReadAsync(gateway.PostAsJsonAsync(ValidateRoute, request));

        status.Should().Be(HttpStatusCode.BadRequest, body.ToString());
        body.GetProperty("errorCode").GetString().Should().Be(errorCode);
    }

    [Fact]
    public async Task AllowedAuthorities_RejectEveryOtherHost()
    {
        var tenant = await SeedTenantAsync();
        using var signer = new TestSigner();
        var keyId = await SeedSignatureKeyAsync(tenant, signer);
        await using var restricted = fixture.Factory.WithWebHostBuilder(
            builder => builder.UseSetting("SignatureValidation:AllowedAuthorities:0", "API.example.com:443"));
        using var gateway = ClientFor(restricted, TestTokenFactory.CreateKeyValidatorToken());

        (await VerdictAsync(gateway, Signed(keyId, signer))).Should().Be("valid");
        (await VerdictAsync(gateway, Signed(keyId, signer, authority: "other.example.com")))
            .Should().Be("SIGNATURE_INVALID");
    }

    /// <summary>Flushes telemetry and runs one detection round with a lock-on-failure-rate rule.</summary>
    private async Task AssertNotLockedAsync(Guid keyId)
    {
        await fixture.Factory.Services.FlushTelemetryAsync();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var condition = RuleCondition.Create(new RuleConditionInput(
            "AUTH_FAILURE_RATE", "PT5M", "GT", new ThresholdInput("static", 50, null, null)));
        var rule = DetectionRule.Create(
            Guid.NewGuid().ToString("N"), condition.Value, RuleAction.Lock, TimeSpan.FromMinutes(30),
            fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow());
        db.DetectionRules.Add(rule);
        await db.SaveChangesAsync();
        try
        {
            var round = await scope.ServiceProvider.GetRequiredService<IEvaluateDetectionRulesHandler>().HandleAsync();

            round.IsSuccess.Should().BeTrue();
            (await db.SecurityAlerts.AsNoTracking().AnyAsync(a => a.KeyId == keyId)).Should().BeFalse();
            (await db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == keyId)).Status.Should().Be(ApiKeyStatus.Active);
        }
        finally
        {
            // 規則對所有金鑰生效，不能留給同一資料庫的其他測試。
            rule.SetActive(false, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync();
        }
    }

    private async Task AllowOnlyAsync(Guid keyId, string cidr)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var policy = await db.AccessPolicies.SingleAsync(p => p.KeyId == keyId);
        db.Entry(policy).Property(p => p.IpAllowlist).CurrentValue = [CidrRange.Parse(cidr).Value.Value];
        await db.SaveChangesAsync();
    }

    /// <summary>A rejected request is spent too: whoever copied it cannot drive the key into lockout.</summary>
    [Fact]
    public async Task ReplaysOfARejectedRequest_RevealNothingAndCountOnce()
    {
        var tenant = await SeedTenantAsync();
        using var signer = new TestSigner();
        var keyId = await SeedSignatureKeyAsync(tenant, signer);
        await AllowOnlyAsync(keyId, "203.0.113.0/24");
        using var gateway = ClientFor(fixture.Factory, TestTokenFactory.CreateKeyValidatorToken());
        for (var i = 0; i < 5; i++)
            (await VerdictAsync(gateway, Signed(keyId, signer))).Should().Be("valid");
        var rejected = Signed(keyId, signer, sourceIp: "198.51.100.7");
        (await VerdictAsync(gateway, rejected)).Should().Be("IP_NOT_ALLOWED");

        for (var i = 0; i < 50; i++)
            (await VerdictAsync(gateway, rejected)).Should().Be("SIGNATURE_REPLAYED");

        await AssertNotLockedAsync(keyId);
    }

    /// <summary>Turning the requirement on is a policy change, not an attack on the key.</summary>
    [Fact]
    public async Task BearerRefusalsForARequiredSignature_DoNotLockTheKey()
    {
        const string scopeName = "toggle:write";
        var tenant = await SeedTenantAsync();
        Guid keyId;
        string rawKey;
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var context = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenant.Id };
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ScopeRegistryEntries.Add(new ScopeRegistryEntry(scopeName));
            keyId = context.AddSeedKey("toggle", consumerId: tenant.Consumer, scopes: [scopeName]).Id;
            rawKey = context.SeededRawKeys["toggle"];
            await db.SaveChangesAsync();
        }

        using var admin = Admin();
        using var gateway = ClientFor(fixture.Factory, TestTokenFactory.CreateKeyValidatorToken());
        var request = new { apiKey = rawKey, sourceIp = "203.0.113.42", requestedScope = scopeName, environment = "Production" };
        await RequireAsync(true);

        for (var i = 0; i < 50; i++)
            (await VerdictAsync(gateway, request)).Should().Be("SIGNATURE_REQUIRED");

        await AssertNotLockedAsync(keyId);
        await RequireAsync(false);
        (await VerdictAsync(gateway, request)).Should().Be("valid");

        async Task RequireAsync(bool required)
        {
            var (status, body) = await ReadAsync(admin.PutAsJsonAsync(
                $"/api/v1/admin/scopes/{scopeName}/signature-requirement", new { required, force = true }));
            status.Should().Be(HttpStatusCode.OK, body.ToString());
        }
    }

    /// <summary>A gateway set to the wrong environment refuses every key it serves; none may be locked.</summary>
    [Theory]
    [InlineData("Bearer")]
    [InlineData("Signature")]
    public async Task RefusalsForTheWrongEnvironment_AreNotCountedAgainstTheKey(string credential)
    {
        var tenant = await SeedTenantAsync();
        using var signer = new TestSigner();
        Guid keyId;
        Func<object> request;
        if (credential == "Signature")
        {
            keyId = await SeedSignatureKeyAsync(tenant, signer);
            request = () => Signed(keyId, signer, environment: "Sandbox");
        }
        else
        {
            using var scope = fixture.Factory.Services.CreateScope();
            var context = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenant.Id };
            keyId = context.AddSeedKey("misconfigured", consumerId: tenant.Consumer).Id;
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
            var bearer = new
            {
                apiKey = context.SeededRawKeys["misconfigured"],
                sourceIp = "203.0.113.42",
                requestedScope = "seed:read",
                environment = "Sandbox",
            };
            request = () => bearer;
        }

        var start = fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow().AddMinutes(-1);
        using var gateway = ClientFor(fixture.Factory, TestTokenFactory.CreateKeyValidatorToken());
        for (var i = 0; i < 50; i++)
            (await VerdictAsync(gateway, request())).Should().Be("ENVIRONMENT_MISMATCH");

        await AssertNotLockedAsync(keyId);
        var samples = await fixture.Factory.Services.GetRequiredService<IUsageMetricsStore>()
            .ReadSamplesAsync(keyId, start, start.AddMinutes(5)).ToListAsync();
        samples.Should().BeEmpty();
    }

    [Fact]
    public async Task ConcurrentReplays_AcceptExactlyOne()
    {
        var tenant = await SeedTenantAsync();
        using var signer = new TestSigner();
        var keyId = await SeedSignatureKeyAsync(tenant, signer);
        using var gateway = ClientFor(fixture.Factory, TestTokenFactory.CreateKeyValidatorToken());
        var request = Signed(keyId, signer);

        var verdicts = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => VerdictAsync(gateway, request)));

        verdicts.Should().ContainSingle(v => v == "valid");
        verdicts.Where(v => v != "valid").Should().HaveCount(19).And.OnlyContain(v => v == "SIGNATURE_REPLAYED");
    }

    /// <summary>A client clock 60 s ahead gives the longest acceptance window: now until created + 300.</summary>
    [Fact]
    public async Task TheNonce_OutlivesEveryMomentTheSignatureIsAcceptable()
    {
        var tenant = await SeedTenantAsync();
        using var signer = new TestSigner();
        var keyId = await SeedSignatureKeyAsync(tenant, signer);
        using var gateway = ClientFor(fixture.Factory, TestTokenFactory.CreateKeyValidatorToken());
        var created = Now + 60;
        (await VerdictAsync(gateway, Signed(keyId, signer, created))).Should().Be("valid");

        using var scope = fixture.Factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<SignatureNonceStore>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var lastAcceptable = DateTimeOffset.FromUnixTimeSeconds(created + 300).AddMilliseconds(999);

        await store.DeleteExpiredAsync(lastAcceptable);
        (await db.SignatureNonces.CountAsync(n => n.KeyId == keyId)).Should().Be(1);
        // 另一個實例的時鐘稍快時也還不能刪。
        await store.DeleteExpiredAsync(lastAcceptable.AddSeconds(59));
        (await db.SignatureNonces.CountAsync(n => n.KeyId == keyId)).Should().Be(1);

        await store.DeleteExpiredAsync(lastAcceptable.AddSeconds(61));
        (await db.SignatureNonces.CountAsync(n => n.KeyId == keyId)).Should().Be(0);
    }

    [Fact]
    public async Task AnUncommittedCleanup_DoesNotMakeValidationWait()
    {
        var expired = Guid.NewGuid();
        await using var cleanup = new NpgsqlConnection(fixture.PostgresConnectionString);
        await cleanup.OpenAsync();
        await ExecuteAsync(cleanup,
            $"""
            INSERT INTO "SignatureNonces" ("KeyId", "Nonce", "ExpiresAt")
            SELECT '{expired}', 'n' || i, now() - interval '1 day' FROM generate_series(1, 20000) i
            """);
        await using var transaction = await cleanup.BeginTransactionAsync();
        await ExecuteAsync(cleanup, """DELETE FROM "SignatureNonces" WHERE "ExpiresAt" < now()""");

        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.OpenConnectionAsync();
        // 只要有任何鎖等待就失敗，而不是慢慢等。
        await db.Database.ExecuteSqlRawAsync("SET lock_timeout = '100ms'");
        var store = scope.ServiceProvider.GetRequiredService<SignatureNonceStore>();
        var live = Guid.NewGuid();

        for (var i = 0; i < 200; i++)
            (await store.TryUseAsync(live, $"live-{i}", DateTimeOffset.UtcNow.AddMinutes(5))).Should().BeTrue();

        await transaction.RollbackAsync();
        await db.Database.ExecuteSqlRawAsync("RESET lock_timeout");
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task ConcurrentRegistrationsOfOnePublicKey_AdmitExactlyOnePerTenant()
    {
        var tenant = await SeedTenantAsync();
        using var admin = Admin();
        using var signer = new TestSigner();

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(
            _ => CreateAsync(admin, tenant, Scope, null, signer.PublicKeyPem)));

        results.Should().ContainSingle(r => r.Status == HttpStatusCode.Created);
        results.Where(r => r.Status != HttpStatusCode.Created).Should().OnlyContain(r =>
            r.Status == HttpStatusCode.Conflict
            && r.Body.GetProperty("errorCode").GetString() == "PUBLIC_KEY_ALREADY_REGISTERED");
    }

    /// <summary>A refusal across tenants would tell one tenant what another one registered.</summary>
    [Fact]
    public async Task TenantsMayRegisterTheSamePublicKey_AndASignatureStillNamesOneKey()
    {
        var first = await SeedTenantAsync();
        var second = await SeedTenantAsync();
        using var admin = Admin();
        using var signer = new TestSigner();
        var (firstStatus, firstKey) = await CreateAsync(admin, first, Scope, null, signer.PublicKeyPem);
        var (secondStatus, secondKey) = await CreateAsync(admin, second, Scope, null, signer.PublicKeyPem);
        firstStatus.Should().Be(HttpStatusCode.Created, firstKey.ToString());
        secondStatus.Should().Be(HttpStatusCode.Created, secondKey.ToString());
        var firstId = firstKey.GetProperty("keyId").GetGuid();
        var secondId = secondKey.GetProperty("keyId").GetGuid();
        using var gateway = ClientFor(fixture.Factory, TestTokenFactory.CreateKeyValidatorToken());

        var request = JsonSerializer.Serialize(Signed(firstId, signer));
        var redirected = request.Replace(firstId.ToString(), secondId.ToString(), StringComparison.Ordinal);
        redirected.Should().NotBe(request);

        (await VerdictAsync(gateway, JsonDocument.Parse(redirected).RootElement)).Should().Be("SIGNATURE_INVALID");
        (await VerdictAsync(gateway, JsonDocument.Parse(request).RootElement)).Should().Be("valid");
    }

    [Fact]
    public async Task RejectedSignatures_AreCountedByReasonOnly()
    {
        var tenant = await SeedTenantAsync();
        using var signer = new TestSigner();
        using var stranger = new TestSigner();
        var keyId = await SeedSignatureKeyAsync(tenant, signer);
        using var gateway = ClientFor(fixture.Factory, TestTokenFactory.CreateKeyValidatorToken());
        var factory = fixture.Factory.Services.GetRequiredService<IMeterFactory>();
        var measurements = new List<string>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Name == "apikeymgmt.signature.rejected" && instrument.Meter.Scope == factory)
                l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            lock (measurements)
                measurements.Add(string.Join(',', tags.ToArray().Select(t => $"{t.Key}={t.Value}")) + $":{value}");
        });
        listener.Start();

        await VerdictAsync(gateway, Signed(keyId, stranger));
        await VerdictAsync(gateway, Signed(Guid.NewGuid(), stranger));
        await VerdictAsync(gateway, Signed(keyId, signer, Now - 3600));

        measurements.Should().Equal("reason=bad_signature:1", "reason=unknown_key:1", "reason=outside_window:1");
    }
}
