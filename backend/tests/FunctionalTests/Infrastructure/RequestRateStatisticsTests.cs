using ApiKeyManagement.Monitoring.Domain;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

public class RequestRateStatisticsTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;

    [Fact]
    public async Task Of_CountsIdleMinutesAsZeroAndTakesTheNearestRankPercentile()
    {
        // 20 分鐘中 2 分鐘有流量：第 19 名（95%）落在較小的那一分鐘。
        var buckets = new[] { Bucket(3, 60), Bucket(7, 600) };

        var statistics = await RequestRateStatistics.OfAsync(
            buckets.ToAsyncEnumerable(), Start, Start.AddMinutes(20), excluded: null);

        statistics.Should().Be(new RequestRateStatistics(Average: 0.55, P95: 1));
    }

    [Fact]
    public async Task Of_AnEmptyPeriodMeasuresNothing()
        => (await RequestRateStatistics.OfAsync(
            AsyncEnumerable.Empty<UsageMinuteBucket>(), Start, Start, excluded: null)).Should().BeNull();

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public async Task Of_LeavesExcludedMinutesOut(int busyMinutes, double expectedP95)
    {
        // 30 分鐘排除 10 分鐘，剩 20：第 19 名在只有一分鐘有流量時是閒置的分鐘。
        var buckets = Enumerable.Range(0, 10 + busyMinutes).Select(i => Bucket(i, i < 10 ? 6000 : 60));

        var statistics = await RequestRateStatistics.OfAsync(
            buckets.ToAsyncEnumerable(), Start, Start.AddMinutes(30), minute => minute < Start.AddMinutes(10));

        statistics.Should().Be(new RequestRateStatistics(busyMinutes / 20d, expectedP95));
    }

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
