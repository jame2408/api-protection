namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>Computes a rule's metric over one key's window (monitoring-detection.md §4.2).</summary>
public static class UsageMetrics
{
    /// <summary>Below this many attempts a single failure would read as a 100% failure rate.</summary>
    public const int MinimumSamplesForFailureRate = 10;

    /// <returns>Null when the window holds too little data to measure.</returns>
    public static double? Measure(RuleCondition condition, IReadOnlyList<UsageSample> samples)
        => condition.Metric switch
        {
            MetricType.AuthFailureCount => samples.Count(s => !s.Success),
            MetricType.AuthFailureRate => samples.Count >= MinimumSamplesForFailureRate
                ? samples.Count(s => !s.Success) * 100d / samples.Count
                : null,
            MetricType.RequestRate => samples.Count / condition.Window.TotalSeconds,
            _ => null,
        };
}
