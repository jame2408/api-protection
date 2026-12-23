namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>Average and 95th percentile of the per-minute request rate, in requests per second.</summary>
public sealed record RequestRateStatistics(double Average, double P95)
{
    /// <summary>
    /// Every whole minute in [since, until) that is not excluded counts; one without a bucket is
    /// an idle minute.
    /// </summary>
    /// <param name="excluded">Null when no minute is.</param>
    /// <returns>Null when there is no minute to measure.</returns>
    public static async Task<RequestRateStatistics?> OfAsync(
        IAsyncEnumerable<UsageMinuteBucket> buckets, DateTimeOffset since, DateTimeOffset until,
        Func<DateTimeOffset, bool>? excluded, CancellationToken cancel = default)
    {
        var minutes = (int)((until - since).Ticks / TimeSpan.TicksPerMinute);
        if (excluded is not null)
            minutes = Enumerable.Range(0, minutes).Count(i => !excluded(since.AddMinutes(i)));
        if (minutes <= 0)
            return null;

        // 只留有流量的分鐘，閒置的以數量計；用 int 讓一週的清單留在大型物件門檻之下。
        var busy = new List<int>();
        var total = 0L;
        await foreach (var bucket in buckets.WithCancellation(cancel))
        {
            if (excluded?.Invoke(bucket.MinuteStart) == true)
                continue;

            busy.Add((int)Math.Min(bucket.Requests, int.MaxValue));
            total += bucket.Requests;
        }

        busy.Sort();
        // Nearest-rank percentile.
        var rank = (int)Math.Ceiling(minutes * 0.95) - (minutes - busy.Count);

        return new RequestRateStatistics(total / 60d / minutes, rank > 0 ? busy[rank - 1] / 60d : 0);
    }
}
