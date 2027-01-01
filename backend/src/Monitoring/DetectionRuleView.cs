using System.Text.Json.Serialization;
using ApiKeyManagement.Monitoring.Domain;

namespace ApiKeyManagement.Monitoring;

/// <summary>Wire shape of a rule (api-spec.md §3.4.1).</summary>
public record DetectionRuleView(
    Guid RuleId,
    string Name,
    ConditionView Condition,
    [property: RuleActionValues]
    string Action,
    string Cooldown,
    bool IsActive,
    DateTimeOffset CreatedAt)
{
    public static DetectionRuleView From(DetectionRule rule) => new(
        rule.Id,
        rule.Name,
        new ConditionView(
            RuleWire.NameOf(RuleWire.Metrics, rule.Condition.Metric),
            RuleWire.Format(rule.Condition.Window),
            RuleWire.NameOf(RuleWire.Operators, rule.Condition.Operator),
            ThresholdView.From(rule.Condition.Threshold)),
        RuleWire.NameOf(RuleWire.Actions, rule.Action),
        RuleWire.Format(rule.Cooldown),
        rule.IsActive,
        rule.CreatedAt);
}

public record ConditionView(
    [property: RuleMetricValues] string Metric,
    string Window,
    [property: RuleOperatorValues] string Operator,
    ThresholdView Threshold);

public record ThresholdView(
    [property: ThresholdTypeValues] string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Value,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Multiplier,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull), BaselineValues]
    string? Baseline)
{
    public static ThresholdView From(RuleThreshold threshold) => new(
        RuleWire.NameOf(RuleWire.ThresholdTypes, threshold.Type),
        threshold.Value,
        threshold.Multiplier,
        threshold.Baseline is { } baseline ? RuleWire.NameOf(RuleWire.Baselines, baseline) : null);
}
