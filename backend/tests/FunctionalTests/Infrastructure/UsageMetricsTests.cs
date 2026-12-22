using ApiKeyManagement.Monitoring.Domain;
using FluentAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

public class UsageMetricsTests
{
    private static readonly RuleCondition FailureRate = Condition(MetricType.AuthFailureRate);

    [Theory]
    [InlineData(UsageMetrics.MinimumSamplesForFailureRate - 1, null)]
    [InlineData(UsageMetrics.MinimumSamplesForFailureRate, 100d)]
    public void FailureRate_NeedsAMinimumNumberOfAttempts(int failures, double? expected)
        => UsageMetrics.Measure(FailureRate, Failures(failures)).Should().Be(expected);

    [Fact]
    public void FailureCount_CountsOnlyFailedAttempts()
    {
        var samples = Failures(3).Append(Failures(1)[0] with { Success = true }).ToList();

        UsageMetrics.Measure(Condition(MetricType.AuthFailureCount), samples).Should().Be(3);
    }

    private static RuleCondition Condition(MetricType metric) => new(
        metric, TimeSpan.FromMinutes(5), RuleOperator.Gt, new RuleThreshold(ThresholdType.Static, 1));

    private static List<UsageSample> Failures(int count) => Enumerable
        .Repeat(new UsageSample("tenant-A", "10.0.0.1", DateTimeOffset.UnixEpoch, Success: false), count)
        .ToList();
}
