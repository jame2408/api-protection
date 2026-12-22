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

        var statistics = RequestRateStatistics.Of(buckets, Start, Start.AddMinutes(20), _ => false);

        statistics.Should().Be(new RequestRateStatistics(Average: 0.55, P95: 1));
    }

    [Fact]
    public void Of_AnEmptyPeriodMeasuresNothing()
        => RequestRateStatistics.Of([], Start, Start, _ => false).Should().BeNull();

    [Fact]
    public void PausedMinutes_AreThoseOverlappingAPause()
    {
        var baseline = UsageBaseline.Start(Guid.Empty, "tenant-A", Start);
        baseline.Pause(Start.AddSeconds(90));
        baseline.Resume(Start.AddMinutes(3));

        Enumerable.Range(0, 4).Select(i => baseline.WasPausedDuring(Start.AddMinutes(i)))
            .Should().Equal(false, true, true, false);
        baseline.Status.Should().Be(BaselineStatus.Observing);
        baseline.ForgetPausesBefore(Start.AddMinutes(3));
        baseline.PausedPeriods.Should().BeEmpty();
    }

    private static UsageMinuteBucket Bucket(int minute, long requests)
        => new(Guid.Empty, Start.AddMinutes(minute), requests);
}
