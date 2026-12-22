using System.Net;
using ApiKeyManagement.Monitoring.Domain;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.GeoIp;

/// <summary>Configuration section "GeoIp".</summary>
public sealed class GeoIpOptions
{
    public const string SectionName = "GeoIp";

    public IList<GeoIpNetwork> Networks { get; } = [];
}

public sealed class GeoIpNetwork
{
    public string Cidr { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
}

/// <summary>Looks addresses up in the configured networks; the most specific one wins.</summary>
public sealed class ConfiguredGeoIpResolver : IGeoIpResolver
{
    private readonly (IPNetwork Network, GeoLocation Location)[] _networks;

    public ConfiguredGeoIpResolver(IOptions<GeoIpOptions> options)
        => _networks = options.Value.Networks
            .Select(n => (
                Network: IPNetwork.Parse(n.Cidr),
                Location: new GeoLocation(n.City, n.Country, n.Latitude, n.Longitude)))
            .OrderByDescending(n => n.Network.PrefixLength)
            .ToArray();

    public GeoLocation? Resolve(string ip)
        => IPAddress.TryParse(ip, out var address)
            ? _networks.FirstOrDefault(n => n.Network.Contains(address)).Location
            : null;
}
