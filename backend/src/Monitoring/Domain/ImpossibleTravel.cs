namespace ApiKeyManagement.Monitoring.Domain;

public sealed record TravelPoint(string Ip, string City, string Country, DateTimeOffset Timestamp);

/// <summary>The two consecutive requests of one key that are farthest apart.</summary>
public sealed record TravelEvidence(TravelPoint From, TravelPoint To, double DistanceKm)
{
    public TimeSpan TimeDelta => To.Timestamp - From.Timestamp;
}

public static class ImpossibleTravel
{
    private const double EarthRadiusKm = 6371;

    /// <param name="samples">Oldest first.</param>
    /// <returns>Null unless two different, locatable addresses follow each other.</returns>
    public static TravelEvidence? Farthest(IReadOnlyList<UsageSample> samples, IGeoIpResolver resolver)
    {
        var located = samples
            .Select(sample => (Sample: sample, Location: resolver.Resolve(sample.SourceIp)))
            .Where(x => x.Location is not null)
            .ToList();

        return located.Zip(located.Skip(1))
            .Where(pair => pair.First.Sample.SourceIp != pair.Second.Sample.SourceIp)
            .Select(pair => new TravelEvidence(
                PointOf(pair.First.Sample, pair.First.Location!),
                PointOf(pair.Second.Sample, pair.Second.Location!),
                DistanceKm(pair.First.Location!, pair.Second.Location!)))
            .MaxBy(evidence => evidence.DistanceKm);
    }

    /// <summary>Great-circle (haversine) distance.</summary>
    public static double DistanceKm(GeoLocation from, GeoLocation to)
    {
        static double Radians(double degrees) => degrees * Math.PI / 180;

        var latitude = Math.Sin(Radians(to.Latitude - from.Latitude) / 2);
        var longitude = Math.Sin(Radians(to.Longitude - from.Longitude) / 2);
        var a = latitude * latitude
            + Math.Cos(Radians(from.Latitude)) * Math.Cos(Radians(to.Latitude)) * longitude * longitude;

        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    private static TravelPoint PointOf(UsageSample sample, GeoLocation location)
        => new(sample.SourceIp, location.City, location.Country, sample.Timestamp);
}
