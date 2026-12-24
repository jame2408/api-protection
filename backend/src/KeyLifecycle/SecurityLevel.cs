using System.Security.Claims;

namespace ApiKeyManagement.KeyLifecycle;

/// <summary>The roles whose suspension a tenant cannot lift.</summary>
internal static class SecurityLevel
{
    public static bool IsHeldBy(ClaimsPrincipal user)
        => user.IsInRole("SecurityAdmin") || user.IsInRole("PlatformAdmin");
}
