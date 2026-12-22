namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>Average and 95th percentile of the per-minute request rate, in requests per second.</summary>
public sealed record RequestRateStatistics(double Average, double P95)
{
    /// <summary>
    /// Every whole minute in [since, until) that is not excluded counts; one without a bucket is
    /// an idle minute.
    /// </summary>
    /// <returns>Null when there is no minute to measure.</returns>
    public static RequestRateStatistics? Of(
        IReadOnlyList<UsageMinuteBucket> buckets, DateTimeOffset since, DateTimeOffset until,
        Func<DateTimeOffset, bool> excluded)
    {
        var requests = buckets.ToDictionary(b => b.MinuteStart, b => b.Requests);
        var rates = new List<double>();
        for (var minute = since; minute < until; minute = minute.AddMinutes(1))
        {
            if (!excluded(minute))
                rates.Add(requests.GetValueOrDefault(minute) / 60d);
        }

        if (rates.Count == 0)
            return null;

        rates.Sort();
        // Nearest-rank percentile.
        var rank = (int)Math.Ceiling(rates.Count * 0.95);

        return new RequestRateStatistics(rates.Average(), rates[rank - 1]);
    }
}
