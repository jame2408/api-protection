using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain;

public enum MetricType
{
    AuthFailureCount,
    AuthFailureRate,
    RequestRate,
    GeoDistance,
}

public enum RuleOperator { Gt, Gte }

public enum ThresholdType { Static, Baseline }

public enum BaselineMetric { P95, Avg }

public sealed record RuleThreshold(
    ThresholdType Type, double? Value = null, double? Multiplier = null, BaselineMetric? Baseline = null);

/// <summary>Unvalidated condition exactly as the client sent it.</summary>
public sealed record RuleConditionInput(string? Metric, string? Window, string? Operator, ThresholdInput? Threshold);

public sealed record ThresholdInput(string? Type, double? Value, double? Multiplier, string? Baseline);

public sealed record RuleCondition(MetricType Metric, TimeSpan Window, RuleOperator Operator, RuleThreshold Threshold)
{
    private static readonly TimeSpan MaxWindow = TimeSpan.FromHours(24);

    public bool IsExceeded(double actual, double threshold)
        => Operator == RuleOperator.Gt ? actual > threshold : actual >= threshold;

    public static Result<RuleCondition, Failure> Create(RuleConditionInput? input)
    {
        if (input is null
            || !RuleWire.Metrics.TryGetValue(input.Metric ?? string.Empty, out var metric)
            || !RuleWire.Operators.TryGetValue(input.Operator ?? string.Empty, out var @operator)
            || RuleWire.ParseDuration(input.Window) is not { } window
            || window <= TimeSpan.Zero
            || window > MaxWindow
            || ParseThreshold(input.Threshold, metric) is not { } threshold)
        {
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorConditionInvalid);
        }

        return new RuleCondition(metric, window, @operator, threshold);
    }

    private static RuleThreshold? ParseThreshold(ThresholdInput? input, MetricType metric)
    {
        if (input is null || !RuleWire.ThresholdTypes.TryGetValue(input.Type ?? string.Empty, out var type))
            return null;

        if (type == ThresholdType.Static)
            return input.Value is >= 0 ? new RuleThreshold(type, input.Value) : null;

        // 基線只有請求速率一種（UsageBaseline 不記其他指標）。
        return metric == MetricType.RequestRate
            && input.Multiplier is > 0
            && RuleWire.Baselines.TryGetValue(input.Baseline ?? string.Empty, out var baseline)
                ? new RuleThreshold(type, Multiplier: input.Multiplier, Baseline: baseline)
                : null;
    }
}
