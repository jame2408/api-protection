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
    public static Result<RuleCondition, Failure> Create(RuleConditionInput input)
    {
        var threshold = input.Threshold!;

        return new RuleCondition(
            RuleWire.Metrics[input.Metric!],
            RuleWire.ParseDuration(input.Window)!.Value,
            RuleWire.Operators[input.Operator!],
            new RuleThreshold(RuleWire.ThresholdTypes[threshold.Type!], threshold.Value));
    }
}
