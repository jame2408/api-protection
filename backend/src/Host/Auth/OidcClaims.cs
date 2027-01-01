using System.Security.Claims;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.IdentityModel.Tokens;

namespace ApiKeyManagement.Api.Auth;

/// <summary>The claim names the IdP uses (ADR-036 §2); unset ones keep the api-spec §2.1 names.</summary>
public sealed record OidcClaimNames(string Role, string TenantId, string ConsumerId)
{
    public static OidcClaimNames From(IConfiguration configuration)
        => new(
            Name(configuration, "Jwt:Claims:Role", "role"),
            Name(configuration, "Jwt:Claims:TenantId", "tenantId"),
            Name(configuration, "Jwt:Claims:ConsumerId", "consumerId"));

    private static string Name(IConfiguration configuration, string key, string fallback)
        => configuration[key] is { } value && !string.IsNullOrWhiteSpace(value) ? value : fallback;
}

/// <summary>
/// Rewrites an IdP principal to the api-spec §2.1 claim names, so authorization, tenant scoping
/// and <c>Actor</c> read one shape whatever the IdP calls them.
/// </summary>
public static class OidcClaims
{
    private static readonly string[] KnownRoles =
        ["PlatformAdmin", "SecurityAdmin", "TenantAdmin", "Consumer", .. MachineRoles.All];

    private static readonly string[] CanonicalNames = ["role", "tenantId", "consumerId"];

    /// <summary>Null when the token cannot be mapped to exactly one identity; it must be rejected.</summary>
    public static ClaimsPrincipal? Normalize(ClaimsPrincipal principal, OidcClaimNames names)
    {
        if (!ControlPlaneAuthentication.HasUsableSubject(principal))
            return null;

        // IdP 常把自家的角色放在同一個 claim，只挑本系統認得的。
        var roles = principal.FindAll(names.Role)
            .Where(c => c.ValueType == ClaimValueTypes.String && KnownRoles.Contains(c.Value, StringComparer.Ordinal))
            .Select(c => c.Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (roles.Count != 1
            || !TryReadSingle(principal, names.TenantId, out var tenantId)
            || !TryReadSingle(principal, names.ConsumerId, out var consumerId))
        {
            return null;
        }

        // 原本叫這三個名稱的 claim 一律丟掉：對應到別的名稱時，它們不是授權依據。
        var claims = principal.Claims
            .Where(c => !CanonicalNames.Contains(c.Type, StringComparer.Ordinal))
            .Append(new Claim("role", roles[0]))
            .ToList();
        if (tenantId is not null)
            claims.Add(new Claim("tenantId", tenantId));
        if (consumerId is not null)
            claims.Add(new Claim("consumerId", consumerId));

        // ClaimsIdentity 查名稱不分大小寫：權杖裡的 "Role"、"TenantID" 會被當成上面這幾個。
        return new ClaimsPrincipal(new CaseSensitiveClaimsIdentity(
            claims, principal.Identity!.AuthenticationType, nameType: "sub", roleType: "role"));
    }

    private static bool TryReadSingle(ClaimsPrincipal principal, string name, out string? value)
    {
        var claims = principal.FindAll(name).ToList();
        value = claims.Count == 1 ? claims[0].Value : null;

        return claims.Count == 0 || (claims.Count == 1 && claims[0].ValueType == ClaimValueTypes.String);
    }
}
