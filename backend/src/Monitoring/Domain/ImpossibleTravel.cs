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

    /// <param name="samples">Oldest first; only the previous one is kept.</param>
    /// <returns>Null unless two different, locatable addresses follow each other.</returns>
    public static async Task<TravelEvidence?> FarthestAsync(
        IAsyncEnumerable<UsageSample> samples, IGeoIpResolver resolver, CancellationToken cancel = default)
    {
        TravelEvidence? farthest = null;
        UsageSample? previous = null;
        GeoLocation? previousLocation = null;
        await foreach (var sample in samples.WithCancellation(cancel))
        {
            var isSameAddress = previous?.SourceIp == sample.SourceIp;
            var location = isSameAddress ? previousLocation : resolver.Resolve(sample.SourceIp);
            if (location is null)
                continue;

            if (previous is not null && !isSameAddress)
            {
                var distance = DistanceKm(previousLocation!, location);
                if (farthest is null || distance > farthest.DistanceKm)
                    farthest = new(PointOf(previous, previousLocation!), PointOf(sample, location), distance);
            }

            (previous, previousLocation) = (sample, location);
        }

        return farthest;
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
