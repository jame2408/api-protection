using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ApiKeyManagement.Api.Auth;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>ADR-036 §1–2: what the API accepts when an external IdP signs the tokens.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class OidcAuthenticationTests(MessagingFixture fixture) : IAsyncLifetime
{
    // 任何人為角色都能讀；租戶路由另外驗 tenantId 對應。
    private const string Scopes = "/api/v1/scopes";
    private const string OwnTenant = "/api/v1/tenants/tenant-1/consumers";
    private const string OtherTenant = "/api/v1/tenants/tenant-2/consumers";

    private FakeIdentityProvider _idp = null!;
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        _idp = await FakeIdentityProvider.StartAsync();
        _factory = OidcHost();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _idp.DisposeAsync();
    }

    [Fact]
    public async Task AValidToken_IsAccepted()
        => (await StatusAsync(_idp.Sign(_idp.Claims()))).Should().Be(HttpStatusCode.OK);

    [Fact]
    public async Task TheSymmetricTestKey_IsNoLongerAccepted()
        => (await StatusAsync(TestTokenFactory.CreateSecurityAdminToken())).Should().Be(HttpStatusCode.Unauthorized);

    [Theory]
    [InlineData("iss", "http://other-issuer.example.test")]
    [InlineData("aud", "another-audience")]
    [InlineData("iss", null)]
    [InlineData("aud", null)]
    [InlineData("sub", null)]
    [InlineData("exp", null)]
    public async Task AWrongOrMissingClaim_IsRejected(string claim, string? value)
    {
        var claims = _idp.Claims();
        if (value is null)
            claims.Remove(claim);
        else
            claims[claim] = value;

        (await StatusAsync(_idp.Sign(claims))).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AnExpiredToken_IsRejected()
    {
        var claims = _idp.Claims();
        claims["exp"] = DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds();

        (await StatusAsync(_idp.Sign(claims))).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AnUnknownKey_IsRejected()
    {
        using var other = RSA.Create(2048);
        var token = FakeIdentityProvider.Sign(
            _idp.Claims(), new RsaSecurityKey(other) { KeyId = "unknown-kid" }, SecurityAlgorithms.RsaSha256);

        (await StatusAsync(token)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AnUnsignedToken_IsRejected()
        => (await StatusAsync(FakeIdentityProvider.WithoutSignature(_idp.Claims()))).Should().Be(HttpStatusCode.Unauthorized);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HmacWithThePublicKeyAsSecret_IsRejected(bool pem)
    {
        var secret = pem
            ? Encoding.ASCII.GetBytes(_idp.Key.ExportSubjectPublicKeyInfoPem())
            : _idp.Key.ExportSubjectPublicKeyInfo();
        var token = FakeIdentityProvider.Sign(
            _idp.Claims(),
            new SymmetricSecurityKey(secret) { KeyId = FakeIdentityProvider.KeyId },
            SecurityAlgorithms.HmacSha256);

        (await StatusAsync(token)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ASymmetricKeyPublishedByTheIdp_StillCannotSign()
    {
        var token = FakeIdentityProvider.Sign(
            _idp.Claims(),
            new SymmetricSecurityKey(_idp.PublishedSymmetricKey) { KeyId = FakeIdentityProvider.SymmetricKeyId },
            SecurityAlgorithms.HmacSha256);

        (await StatusAsync(token)).Should().Be(HttpStatusCode.Unauthorized);
    }

    // ADR-055 §4：同一個 IdP、同一份 JWKS，三張權杖只差簽章演算法。
    [Theory]
    [InlineData(SecurityAlgorithms.RsaSha256, HttpStatusCode.OK)]
    [InlineData(SecurityAlgorithms.EcdsaSha384, HttpStatusCode.OK)]
    [InlineData(SecurityAlgorithms.EcdsaSha256, HttpStatusCode.Unauthorized)]
    public async Task OfThePublishedKeys_OnlyEs256IsRefused(string algorithm, HttpStatusCode expected)
    {
        SecurityKey key = algorithm switch
        {
            SecurityAlgorithms.EcdsaSha256 =>
                new ECDsaSecurityKey(_idp.Es256Key) { KeyId = FakeIdentityProvider.Es256KeyId },
            SecurityAlgorithms.EcdsaSha384 =>
                new ECDsaSecurityKey(_idp.Es384Key) { KeyId = FakeIdentityProvider.Es384KeyId },
            _ => new RsaSecurityKey(_idp.Key) { KeyId = FakeIdentityProvider.KeyId },
        };

        (await StatusAsync(FakeIdentityProvider.Sign(_idp.Claims(), key, algorithm))).Should().Be(expected);
    }

    // 白名單只看標頭：IdP 若仍公布 P-256 公鑰，拿到其私鑰的人可以把標頭寫成別的演算法。
    [Theory]
    [InlineData(SecurityAlgorithms.EcdsaSha384)]
    [InlineData(SecurityAlgorithms.EcdsaSha512)]
    public async Task APublishedP256Key_IsRefusedUnderAnyAlgorithm(string algorithm)
    {
        var key = new ECDsaSecurityKey(_idp.Es256Key) { KeyId = FakeIdentityProvider.Es256KeyId };

        (await StatusAsync(FakeIdentityProvider.Sign(_idp.Claims(), key, algorithm)))
            .Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("/realms/other")]
    [InlineData("x")]
    public async Task MetadataNamingAnotherIssuer_IsNotUsed(string suffix)
    {
        _idp.MetadataIssuer = _idp.Issuer + suffix;
        var log = new CapturingLoggerProvider();
        await using var factory = OidcHost(builder => builder.ConfigureLogging(logging => logging.AddProvider(log)));
        var claims = _idp.Claims();
        claims["iss"] = _idp.MetadataIssuer;

        (await StatusAsync(_idp.Sign(claims), factory: factory)).Should().Be(HttpStatusCode.ServiceUnavailable);
        using var client = factory.CreateClient();
        using var ready = await client.GetAsync("/health/ready");
        ready.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        var error = log.Entries.Should().ContainSingle(
            e => e.Level == LogLevel.Error && e.Message.Contains("Jwt:Authority", StringComparison.Ordinal)).Subject;
        error.Message.Should().NotContain(_idp.Issuer);
    }

    [Theory]
    [InlineData("", "/")]
    [InlineData("/", "")]
    public async Task ATrailingSlash_IsNotAnotherIssuer(string configured, string published)
    {
        _idp.MetadataIssuer = _idp.Issuer + published;
        await using var factory = OidcHost(builder => builder.UseSetting("Jwt:Authority", _idp.Issuer + configured));
        var claims = _idp.Claims();
        claims["iss"] = _idp.MetadataIssuer;

        (await StatusAsync(_idp.Sign(claims), factory: factory)).Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("logout+jwt", HttpStatusCode.Unauthorized)]
    [InlineData("at+jwt", HttpStatusCode.OK)]
    public async Task TheTypHeader_IsCheckedInThisModeToo(string typ, HttpStatusCode expected)
    {
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Claims = _idp.Claims(),
            TokenType = typ,
            SigningCredentials = new SigningCredentials(
                new RsaSecurityKey(_idp.Key) { KeyId = FakeIdentityProvider.KeyId }, SecurityAlgorithms.RsaSha256),
        });

        (await StatusAsync(token)).Should().Be(expected);
    }

    private static readonly string[] TwoRoles = ["TenantAdmin", "PlatformAdmin"];
    private static readonly string[] NoKnownRole = ["offline_access", "Auditor"];
    private static readonly string[] TwoMachineRoles = ["KeyValidator", "LeakReporter"];
    private static readonly string[] OldAndNewMachineRole = ["System", "KeyValidator"];

    public static TheoryData<object?> UnusableRoles => new()
    {
        null,
        "Auditor",
        "tenantadmin",
        "",
        TwoRoles,
        TwoMachineRoles,
        OldAndNewMachineRole,
        NoKnownRole,
        Array.Empty<string>(),
        7,
    };

    [Theory]
    [MemberData(nameof(UnusableRoles))]
    public async Task WithoutExactlyOneKnownRole_TheTokenIsRejected(object? role)
        => (await StatusAsync(WithRole(role))).Should().Be(HttpStatusCode.Unauthorized);

    [Theory]
    [InlineData("offline_access", "TenantAdmin")]
    [InlineData("TenantAdmin", "TenantAdmin")]
    public async Task OneKnownRoleAmongOthers_IsUsed(string first, string second)
        => (await StatusAsync(WithRole(new[] { first, second }), OwnTenant)).Should().Be(HttpStatusCode.OK);

    [Fact]
    public async Task SeveralTenantIds_AreRejected()
    {
        var claims = _idp.Claims();
        claims["tenantId"] = new[] { "tenant-1", "tenant-2" };

        (await StatusAsync(_idp.Sign(claims))).Should().Be(HttpStatusCode.Unauthorized);
    }

    // claim 名稱區分大小寫：IdP 可能把使用者能編輯的屬性放進名稱相近的 claim。
    [Theory]
    [InlineData("Role", "PlatformAdmin")]
    [InlineData("TenantID", "tenant-2")]
    [InlineData("tenantid", "tenant-2")]
    public async Task AClaimNamedLikeOurs_ChangesNothing(string name, string value)
    {
        var claims = new Dictionary<string, object> { [name] = value };
        foreach (var (key, own) in _idp.Claims())
            claims[key] = own;
        claims["role"] = "TenantAdmin";
        claims["tenantId"] = "tenant-1";
        var token = _idp.Sign(claims);

        (await StatusAsync(token, OwnTenant)).Should().Be(HttpStatusCode.OK);
        (await StatusAsync(token, OtherTenant)).Should().Be(HttpStatusCode.Forbidden);
        (await StatusAsync(token, "/api/v1/admin/settings")).Should().Be(HttpStatusCode.Forbidden);
    }

    // 登出以 sub 與 iat 判定：名稱相近的 claim 不能讓已登出的人換一個身分或簽發時間。
    [Theory]
    [InlineData("Sub", "someone-else")]
    [InlineData("IAT", 4102444800L)]
    public void TheMappedIdentity_IsNotReadByOtherSpellings(string name, object value)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(name, value.ToString()!), new Claim("sub", "user-1"), new Claim("iat", "1700000000"),
            new Claim("role", "TenantAdmin"),
        ]));

        var mapped = OidcClaims.Normalize(principal, new OidcClaimNames("role", "tenantId", "consumerId"))!;

        mapped.FindFirst("sub")!.Value.Should().Be("user-1");
        mapped.FindFirst("iat")!.Value.Should().Be("1700000000");
    }

    [Fact]
    public async Task TenantScope_FollowsTheTenantClaim()
    {
        var token = _idp.Sign(_idp.Claims());

        (await StatusAsync(token, OwnTenant)).Should().Be(HttpStatusCode.OK);
        (await StatusAsync(token, OtherTenant)).Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("KeyValidator")]
    [InlineData("System")]
    public async Task AMachineToken_ReachesValidateKey(string role)
    {
        using var response = await ValidateAsync(_factory, WithRole(role));

        response.StatusCode.Should().Be(HttpStatusCode.OK, "WWW-Authenticate: {0}", response.Headers.WwwAuthenticate);
    }

    [Theory]
    [InlineData("KeyValidator", HttpStatusCode.OK)]
    [InlineData("System", HttpStatusCode.Unauthorized)]
    public async Task WithTheLegacyRoleSwitchedOff_OnlySystemIsRefused(string role, HttpStatusCode expected)
    {
        await using var factory = OidcHost(builder => builder.UseSetting("Jwt:AcceptLegacySystemRole", "false"));

        using var response = await ValidateAsync(factory, WithRole(role));

        response.StatusCode.Should().Be(expected);
    }

    private static async Task<HttpResponseMessage> ValidateAsync(WebApplicationFactory<Program> factory, string token)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return await client.PostAsJsonAsync(
            "/api/internal/v1/validate-key",
            new { apiKey = "NOTAREALKEY", sourceIp = "203.0.113.1", requestedScope = "orders:read", environment = "Production" });
    }

    [Fact]
    public async Task ConfiguredClaimNames_ReplaceTheDefaultOnes()
    {
        await using var factory = OidcHost(builder =>
        {
            builder.UseSetting("Jwt:Claims:Role", "https://example.test/role");
            builder.UseSetting("Jwt:Claims:TenantId", "org_id");
        });
        var claims = _idp.Claims();
        claims["https://example.test/role"] = "TenantAdmin";
        claims["org_id"] = "tenant-2";
        // 沒對應到的預設名稱一律丟掉，不能讓它蓋過對應結果。
        claims["role"] = "PlatformAdmin";
        claims["tenantId"] = "tenant-1";
        var token = _idp.Sign(claims);

        (await StatusAsync(token, OtherTenant, factory)).Should().Be(HttpStatusCode.OK);
        (await StatusAsync(token, OwnTenant, factory)).Should().Be(HttpStatusCode.Forbidden);
    }

    // 中介軟體目前本來就略過 JWKS 內的對稱金鑰；這條守住不靠它的那一層。
    [Fact]
    public void OnlyAsymmetricAlgorithms_AreAccepted()
    {
        var options = _factory.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        options.TokenValidationParameters.ValidAlgorithms.Should().NotBeEmpty()
            .And.OnlyContain(a => a[0] == 'R' || a[0] == 'P' || a[0] == 'E')
            .And.NotContain(SecurityAlgorithms.EcdsaSha256);
    }

    private string WithRole(object? role)
    {
        var claims = _idp.Claims();
        if (role is null)
            claims.Remove("role");
        else
            claims["role"] = role;
        return _idp.Sign(claims);
    }

    private WebApplicationFactory<Program> OidcHost(Action<IWebHostBuilder>? configure = null)
        => fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jwt:SigningKey", "");
            builder.UseSetting("Jwt:Authority", _idp.Issuer);
            builder.UseSetting("Jwt:Audience", FakeIdentityProvider.Audience);
            configure?.Invoke(builder);
        });

    private async Task<HttpStatusCode> StatusAsync(
        string token, string path = Scopes, WebApplicationFactory<Program>? factory = null)
    {
        using var client = (factory ?? _factory).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.GetAsync(path);
        return response.StatusCode;
    }
}
