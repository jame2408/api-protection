using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.SharedWeb;

public static class HttpSecurityEvents
{
    /// <summary>The event as the current request describes it; identity only from a verified token.</summary>
    public static SecurityEvent From(HttpContext http, string type, string? reason = null)
    {
        var address = http.Connection.RemoteIpAddress;
        if (address is { IsIPv4MappedToIPv6: true })
            address = address.MapToIPv4();
        var user = http.User;
        var userAgent = http.Request.Headers.UserAgent;

        return new SecurityEvent(type)
        {
            Reason = reason,
            SourceIp = address?.ToString(),
            Subject = user.FindFirst("sub")?.Value,
            Role = user.FindFirst("role")?.Value,
            TenantId = user.FindFirst("tenantId")?.Value,
            Method = http.Request.Method,
            Route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText,
            UserAgent = userAgent.Count > 0 ? userAgent[^1] : null,
        };
    }
}
