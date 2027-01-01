using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ApiKeyManagement.TestInfrastructure;

/// <summary>
/// Single signing point for functional-test JWTs (ADR-024 §5 Rule 5: step definitions must
/// not assemble tokens themselves). Signs with the same symmetric key
/// <see cref="ApiKeyManagementWebApplicationFactory"/> injects into the test host via
/// "Jwt:SigningKey" — same pattern as the ApiKeyHashing:Pepper test constant.
/// </summary>
public static class TestTokenFactory
{
    // ADR-024 §5: the one place this Base64 (32-byte) test signing key is declared;
    // ApiKeyManagementWebApplicationFactory reads this same constant for env var injection.
    // Decodes to the 32-byte ASCII string "functional-test-jwt-signing-32b!" (same
    // fake-secret pattern as ApiKeyHashing:Pepper — not a real secret).
    public const string SigningKeyBase64 = "ZnVuY3Rpb25hbC10ZXN0LWp3dC1zaWduaW5nLTMyYiE=";

    private static readonly JsonWebTokenHandler Handler = new();

    private static readonly SigningCredentials Credentials = new(
        new SymmetricSecurityKey(Convert.FromBase64String(SigningKeyBase64)),
        SecurityAlgorithms.HmacSha256);

    /// <summary>SecurityAdmin token — api-spec.md §2.1 role with cross-tenant alert/audit-log access.</summary>
    public static string CreateSecurityAdminToken(
        string sub = "security-admin-1", string? name = null) =>
        CreateToken(sub, role: "SecurityAdmin", tenantId: null, consumerId: null, name);

    /// <summary>PlatformAdmin token — platform-wide, carries no tenantId (api-spec.md §2.1).</summary>
    public static string CreatePlatformAdminToken(
        string sub = "platform-admin-1", string? name = null) =>
        CreateToken(sub, role: "PlatformAdmin", tenantId: null, consumerId: null, name);

    /// <summary>TenantAdmin token — scoped to a single tenant's own resources. A null claim is
    /// omitted, for the "missing claim" rejection cases.</summary>
    public static string CreateTenantAdminToken(
        string sub = "tenant-admin-1", string? tenantId = "tenant-1", string? name = null) =>
        CreateToken(sub, role: "TenantAdmin", tenantId, consumerId: null, name);

    /// <summary>Consumer token — scoped to a single tenant + consumer's own keys.</summary>
    public static string CreateConsumerToken(
        string sub = "consumer-1",
        string? tenantId = "tenant-1",
        string? consumerId = "consumer-1",
        string? name = null) =>
        CreateToken(sub, role: "Consumer", tenantId, consumerId, name);

    /// <summary>The gateway's machine role: validate-key only.</summary>
    public static string CreateKeyValidatorToken(
        string sub = "gateway", string? name = null) =>
        CreateToken(sub, role: "KeyValidator", tenantId: null, consumerId: null, name);

    /// <summary>The secret scanner's machine role: leaked-keys only.</summary>
    public static string CreateLeakReporterToken(
        string sub = "secret-scanner", string? name = null) =>
        CreateToken(sub, role: "LeakReporter", tenantId: null, consumerId: null, name);

    /// <summary>An external detector's machine role: lock only.</summary>
    public static string CreateKeyLockerToken(
        string sub = "monitoring-service", string? name = null) =>
        CreateToken(sub, role: "KeyLocker", tenantId: null, consumerId: null, name);

    /// <summary>
    /// The legacy System role, accepted while <c>Jwt:AcceptLegacySystemRole</c> is on. Passes
    /// authentication; "human-only" business guards (e.g. Suspend) reject it as a business
    /// Failure, not a 403 (ADR-024 §2).
    /// </summary>
    public static string CreateSystemToken(
        string sub = "monitoring-service", string? name = null) =>
        CreateToken(sub, role: "System", tenantId: null, consumerId: null, name);

    /// <summary>A person's token that also carries a machine role, as only a careless issuer would sign.</summary>
    public static string CreateMixedRoleToken(string machineRole)
        => CreateToken(
            "mixed-roles", role: new[] { "TenantAdmin", machineRole }, tenantId: "tenant-1", consumerId: null,
            name: Guid.NewGuid().ToString());

    /// <summary>The OAuth client the agent scenarios' host knows as an AI agent.</summary>
    public const string AgentClient = "ai-assistant";

    /// <summary>The OAuth client the same host knows as a person's own tool.</summary>
    public const string HumanClient = "admin-console";

    /// <summary>A token with claims beyond the usual ones, such as the client it was issued to.</summary>
    public static string CreateTokenWith(
        object role, IReadOnlyDictionary<string, object> extraClaims, string sub = "user-1",
        string? tenantId = "tenant-1", string? consumerId = null) =>
        CreateToken(sub, role, tenantId, consumerId, name: null, extraClaims: extraClaims);

    /// <summary>A token an AI agent obtained for a person.</summary>
    public static string CreateAgentToken(
        string role = "TenantAdmin", string sub = "tenant-admin-1",
        string? tenantId = "tenant-1", string? consumerId = null) =>
        CreateTokenWith(role, new Dictionary<string, object> { ["client_id"] = AgentClient }, sub, tenantId, consumerId);

    /// <summary>A signed token of exactly these bytes, for claims a dictionary cannot express.</summary>
    public static string SignPayload(byte[] payload)
    {
        var header = Base64UrlEncoder.Encode("{\"alg\":\"HS256\",\"typ\":\"JWT\"}");
        var content = $"{header}.{Base64UrlEncoder.Encode(payload)}";
        var signature = HMACSHA256.HashData(
            Convert.FromBase64String(SigningKeyBase64), Encoding.ASCII.GetBytes(content));

        return $"{content}.{Base64UrlEncoder.Encode(signature)}";
    }

    /// <summary>The caller <paramref name="url"/> accepts: an internal endpoint's machine role, else PlatformAdmin.</summary>
    public static string CreateTokenFor(string url) => url switch
    {
        _ when url.Contains("validate-key", StringComparison.Ordinal) => CreateKeyValidatorToken(),
        _ when url.Contains("leaked-keys", StringComparison.Ordinal) => CreateLeakReporterToken(),
        _ when url.StartsWith("/internal/keys", StringComparison.Ordinal) => CreateKeyLockerToken(),
        _ => CreatePlatformAdminToken()
    };

    /// <summary>A SecurityAdmin token that expired an hour ago.</summary>
    public static string CreateExpiredToken()
        => CreateToken(
            "security-admin-1", role: "SecurityAdmin", tenantId: null, consumerId: null, name: null,
            expires: DateTime.UtcNow.AddHours(-1));

    /// <summary>A well-formed SecurityAdmin token signed with a key the host does not know.</summary>
    public static string CreateTokenSignedWithAnotherKey()
        => CreateToken(
            "security-admin-1", role: "SecurityAdmin", tenantId: null, consumerId: null, name: null,
            credentials: new SigningCredentials(
                new SymmetricSecurityKey("another-functional-test-key-32b!"u8.ToArray()),
                SecurityAlgorithms.HmacSha256));

    private static string CreateToken(
        string sub, object role, string? tenantId, string? consumerId, string? name,
        DateTime? expires = null, SigningCredentials? credentials = null,
        IReadOnlyDictionary<string, object>? extraClaims = null)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = sub,
            ["role"] = role
        };

        if (tenantId is not null)
        {
            claims["tenantId"] = tenantId;
        }

        if (consumerId is not null)
        {
            claims["consumerId"] = consumerId;
        }

        if (name is not null)
        {
            claims["name"] = name;
        }

        foreach (var (type, value) in extraClaims ?? new Dictionary<string, object>())
            claims[type] = value;

        var descriptor = new SecurityTokenDescriptor
        {
            Claims = claims,
            IssuedAt = (expires ?? DateTime.UtcNow).AddHours(-1),
            NotBefore = (expires ?? DateTime.UtcNow).AddHours(-1),
            Expires = expires ?? DateTime.UtcNow.AddHours(1),
            SigningCredentials = credentials ?? Credentials
        };

        return Handler.CreateToken(descriptor);
    }

    /// <summary>A token whose <c>iat</c> is exactly <paramref name="issuedAt"/>, or absent; it is valid for an hour from now.</summary>
    public static string CreateTokenIssuedAt(
        DateTimeOffset? issuedAt, string sub, string role = "PlatformAdmin")
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = sub,
            ["role"] = role,
            ["name"] = Guid.NewGuid().ToString(),
            ["exp"] = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds(),
        };
        if (issuedAt is { } at)
            claims["iat"] = at.ToUnixTimeSeconds();

        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(
            new SecurityTokenDescriptor { Claims = claims, SigningCredentials = Credentials });
    }
}
