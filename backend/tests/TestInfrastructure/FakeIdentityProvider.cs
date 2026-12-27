using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ApiKeyManagement.TestInfrastructure;

/// <summary>
/// ADR-036: a loopback IdP serving discovery and JWKS, so the OIDC mode is tested over the same
/// HTTP retrieval the host does in production. The signing keys exist only for one test run.
/// </summary>
public sealed class FakeIdentityProvider : IAsyncDisposable
{
    public const string Audience = "fake-api-audience";
    public const string KeyId = "fake-key-1";
    public const string SymmetricKeyId = "fake-oct-key";
    public const string Es256KeyId = "fake-es256-key";
    public const string Es384KeyId = "fake-es384-key";

    private static readonly JsonWebTokenHandler Handler = new() { SetDefaultTimesOnTokenCreation = false };

    private readonly WebApplication _app;

    private FakeIdentityProvider(WebApplication app, RSA key)
    {
        _app = app;
        Key = key;
    }

    public RSA Key { get; }

    /// <summary>Published like the others: a token signed with it is refused for its algorithm only (ADR-055).</summary>
    public ECDsa Es256Key { get; } = CreateEcKey(ECCurve.NamedCurves.nistP256);

    public ECDsa Es384Key { get; } = CreateEcKey(ECCurve.NamedCurves.nistP384);

    /// <summary>False while the IdP is out of service: discovery and JWKS answer 503.</summary>
    public bool Available { get; set; } = true;

    /// <summary>Published in the JWKS although it is symmetric; no token signed with it may pass.</summary>
    public byte[] PublishedSymmetricKey { get; } = RandomNumberGenerator.GetBytes(64);

    public string Issuer { get; private set; } = string.Empty;

    /// <summary>The issuer the discovery document claims, when it is not <see cref="Issuer"/>.</summary>
    public string? MetadataIssuer { get; set; }

    public static async Task<FakeIdentityProvider> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        // macOS 到第一次使用才產生金鑰，而且沒有鎖：公布公鑰與簽發權杖同時觸發時會各得到一把。
        var key = RSA.Create(2048);
        key.ExportParameters(includePrivateParameters: false);
        var provider = new FakeIdentityProvider(app, key);

        app.MapGet("/.well-known/openid-configuration", () => provider.Serve(new Dictionary<string, object>
        {
            ["issuer"] = provider.MetadataIssuer ?? provider.Issuer,
            ["jwks_uri"] = provider.Issuer + "/jwks",
        }));
        app.MapGet("/jwks", () => provider.Serve(new { keys = provider.PublishedKeys() }));

        await app.StartAsync();
        provider.Issuer = app.Urls.Single();
        return provider;
    }

    // 與 RSA 相同的理由：先產生好再公布與簽發。
    private static ECDsa CreateEcKey(ECCurve curve)
    {
        var key = ECDsa.Create(curve);
        key.ExportParameters(includePrivateParameters: false);
        return key;
    }

    private IResult Serve(object document)
        => Available ? Results.Json(document) : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    /// <summary>The claims of a valid TenantAdmin token; tests change one thing at a time.</summary>
    public Dictionary<string, object> Claims() => new()
    {
        ["iss"] = Issuer,
        ["aud"] = Audience,
        ["sub"] = "fake-user",
        ["role"] = "TenantAdmin",
        ["tenantId"] = "tenant-1",
        ["nbf"] = DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds(),
        ["iat"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        ["exp"] = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds(),
    };

    public string Sign(IDictionary<string, object> claims)
        => Sign(claims, new RsaSecurityKey(Key) { KeyId = KeyId }, SecurityAlgorithms.RsaSha256);

    public static string Sign(IDictionary<string, object> claims, SecurityKey key, string algorithm)
        => Handler.CreateToken(new SecurityTokenDescriptor
        {
            Claims = claims,
            SigningCredentials = new SigningCredentials(key, algorithm),
        });

    public static string WithoutSignature(IDictionary<string, object> claims)
        => Handler.CreateToken(new SecurityTokenDescriptor { Claims = claims });

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        Key.Dispose();
        Es256Key.Dispose();
        Es384Key.Dispose();
    }

    private Dictionary<string, string>[] PublishedKeys()
    {
        var rsa = Key.ExportParameters(includePrivateParameters: false);

        return
        [
            new()
            {
                ["kty"] = "RSA", ["use"] = "sig", ["kid"] = KeyId,
                ["n"] = Base64UrlEncoder.Encode(rsa.Modulus!),
                ["e"] = Base64UrlEncoder.Encode(rsa.Exponent!),
            },
            new()
            {
                ["kty"] = "oct", ["use"] = "sig", ["kid"] = SymmetricKeyId,
                ["k"] = Base64UrlEncoder.Encode(PublishedSymmetricKey),
            },
            EcJwk(Es256Key, Es256KeyId, "P-256"),
            EcJwk(Es384Key, Es384KeyId, "P-384"),
        ];
    }

    private static Dictionary<string, string> EcJwk(ECDsa key, string keyId, string curve)
    {
        var point = key.ExportParameters(includePrivateParameters: false).Q;

        return new()
        {
            ["kty"] = "EC",
            ["use"] = "sig",
            ["kid"] = keyId,
            ["crv"] = curve,
            ["x"] = Base64UrlEncoder.Encode(point.X!),
            ["y"] = Base64UrlEncoder.Encode(point.Y!),
        };
    }
}
