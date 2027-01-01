using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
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
public sealed record RuleConditionInput(
    [property: Description("要觀察的指標"), Required, RuleMetricValues]
    string? Metric,
    [property: Description("偵測時間窗口，ISO 8601 Duration（例如 PT1M），大於 0、不超過 24 小時"), Required]
    string? Window,
    [property: Description("GT 為大於門檻，GTE 為大於等於"), Required, RuleOperatorValues]
    string? Operator,
    [property: Required]
    ThresholdInput? Threshold);

public sealed record ThresholdInput(
    [property: Description("static 為固定值；baseline 為基線的倍數，只能搭配 REQUEST_RATE"), Required]
    [property: ThresholdTypeValues]
    string? Type,
    [property: Description("static 時必填，不得小於 0；AUTH_FAILURE_RATE 為百分比")]
    double? Value,
    [property: Description("baseline 時必填，大於 0")]
    double? Multiplier,
    [property: Description("baseline 時必填：基線取哪個統計值"), BaselineValues]
    string? Baseline);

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
