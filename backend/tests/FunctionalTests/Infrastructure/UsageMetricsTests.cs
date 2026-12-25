using ApiKeyManagement.Monitoring.Domain;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

public class UsageMetricsTests
{
    private static readonly RuleCondition FailureRate = Condition(MetricType.AuthFailureRate);

    [Theory]
    [InlineData(UsageMetrics.MinimumSamplesForFailureRate - 1, null)]
    [InlineData(UsageMetrics.MinimumSamplesForFailureRate, 100d)]
    public void FailureRate_NeedsAMinimumNumberOfAttempts(int failures, double? expected)
        => UsageMetrics.Measure(FailureRate, Counts(failures, failures)).Should().Be(expected);

    [Fact]
    public void FailureCount_CountsOnlyFailedAttempts()
        => UsageMetrics.Measure(Condition(MetricType.AuthFailureCount), Counts(4, 3)).Should().Be(3);

    private static RuleCondition Condition(MetricType metric) => new(
        metric, TimeSpan.FromMinutes(5), RuleOperator.Gt, new RuleThreshold(ThresholdType.Static, 1));

    private static AttemptCounts Counts(int total, int failures) => new(Guid.NewGuid(), total, failures);
}
