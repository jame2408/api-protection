using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.SharedWeb;

public static class HttpSecurityEvents
{
    /// <summary>
    /// A 403 given before any handler: <c>ROLE_DENIED</c>, or <c>CROSS_TENANT_DENIED</c> when the route names
    /// another tenant than the caller's — still an attempt on that tenant, whatever stopped it.
    /// </summary>
    /// <param name="roleDenialReason">The reason of a <c>ROLE_DENIED</c>.</param>
    public static SecurityEvent Forbidden(HttpContext http, string? roleDenialReason = null)
    {
        var target = http.Request.RouteValues["tenantId"] as string;
        var own = http.User.FindFirst("tenantId")?.Value;
        var crossTenant = target is not null && !string.IsNullOrEmpty(own)
                                             && !string.Equals(own, target, StringComparison.Ordinal);
        var securityEvent = crossTenant
            ? From(http, SecurityEventTypes.CrossTenantDenied, "tenant")
            : From(http, SecurityEventTypes.RoleDenied, roleDenialReason);

        return securityEvent with { TargetTenantId = target };
    }

    /// <summary>The event as the current request describes it; identity only from a verified token.</summary>
    public static SecurityEvent From(HttpContext http, string type, string? reason = null)
    {
        var address = http.Connection.RemoteIpAddress;
        var user = http.User;
        var userAgent = http.Request.Headers.UserAgent;

        return new SecurityEvent(type)
        {
            Reason = reason,
            SourceIp = address is null ? null : SourceAddresses.Canonical(address),
            Subject = user.FindFirst("sub")?.Value,
            Role = user.FindFirst("role")?.Value,
            TenantId = user.FindFirst("tenantId")?.Value,
            Method = http.Request.Method,
            Route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText,
            UserAgent = userAgent.Count > 0 ? userAgent[^1] : null,
            Agent = user.FindFirst(Actor.AgentClaim)?.Value,
        };
    }
}
