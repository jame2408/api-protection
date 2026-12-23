namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>Computes a rule's metric over one key's window (monitoring-detection.md §4.2).</summary>
public static class UsageMetrics
{
    /// <summary>Below this many attempts a single failure would read as a 100% failure rate.</summary>
    public const int MinimumSamplesForFailureRate = 10;

    /// <returns>Null when the window holds too little data to measure.</returns>
    public static double? Measure(RuleCondition condition, AttemptCounts counts)
        => condition.Metric switch
        {
            MetricType.AuthFailureCount => counts.Failures,
            MetricType.AuthFailureRate => counts.Total >= MinimumSamplesForFailureRate
                ? counts.Failures * 100d / counts.Total
                : null,
            MetricType.RequestRate => counts.Total / condition.Window.TotalSeconds,
            _ => null,
        };
}
