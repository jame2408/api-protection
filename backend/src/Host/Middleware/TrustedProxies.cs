using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// ADR-034 §3: behind the admin console and an Ingress the connecting address is the proxy's.
/// X-Forwarded-For is honoured only for the configured networks; nothing is trusted by default.
/// </summary>
public static class TrustedProxies
{
    /// <summary>Must be the first middleware, so that everything after it sees the original address.</summary>
    /// <param name="forwardLimit">How many proxies are in the path; walking further back would take an
    /// address the caller wrote.</param>
    public static void UseTrustedProxies(
        this WebApplication app, IReadOnlyList<IPNetwork> networks, int forwardLimit)
    {
        if (networks.Count == 0)
            return;

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor,
            ForwardLimit = forwardLimit,
        };
        // 框架預設信任 loopback。
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var network in networks)
            options.KnownIPNetworks.Add(network);

        app.UseForwardedHeaders(options);
    }
}
