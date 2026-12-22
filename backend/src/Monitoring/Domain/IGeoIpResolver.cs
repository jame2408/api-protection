namespace ApiKeyManagement.Monitoring.Domain;

public sealed record GeoLocation(string City, string Country, double Latitude, double Longitude);

public interface IGeoIpResolver
{
    /// <returns>Null for an address of unknown location.</returns>
    GeoLocation? Resolve(string ip);
}
