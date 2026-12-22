using ApiKeyManagement.Monitoring.Domain;
using FluentAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

public class RequestRateStatisticsTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;

    [Fact]
    public void Of_CountsIdleMinutesAsZeroAndTakesTheNearestRankPercentile()
    {
        // 20 分鐘中 2 分鐘有流量：第 19 名（95%）落在較小的那一分鐘。
        var buckets = new[] { Bucket(3, 60), Bucket(7, 600) };

        var statistics = RequestRateStatistics.Of(buckets, Start, Start.AddMinutes(20));

        statistics.Should().Be(new RequestRateStatistics(Average: 0.55, P95: 1));
    }

    [Fact]
    public void Of_AnEmptyPeriodMeasuresNothing()
        => RequestRateStatistics.Of([], Start, Start).Should().BeNull();

    private static UsageMinuteBucket Bucket(int minute, long requests)
        => new(Guid.Empty, Start.AddMinutes(minute), requests);
}
