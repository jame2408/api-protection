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
    // 最多回推兩跳：Ingress → 管理介面 → API。
    private const int MaxHops = 2;

    /// <summary>Must be the first middleware, so that everything after it sees the original address.</summary>
    public static void UseTrustedProxies(this WebApplication app, IReadOnlyList<IPNetwork> networks)
    {
        if (networks.Count == 0)
            return;

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor,
            ForwardLimit = MaxHops,
        };
        // 框架預設信任 loopback。
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var network in networks)
            options.KnownIPNetworks.Add(network);

        app.UseForwardedHeaders(options);
    }
}
