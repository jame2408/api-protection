using System.ComponentModel.DataAnnotations;

namespace ApiKeyManagement.Monitoring.Domain;

// 文件列舉直接取自解析請求的同一份對照表，不另抄一份（ADR-060）。
public sealed class RuleMetricValuesAttribute()
    : AllowedValuesAttribute([.. RuleWire.Metrics.Keys.Order(StringComparer.Ordinal)]);

public sealed class RuleOperatorValuesAttribute()
    : AllowedValuesAttribute([.. RuleWire.Operators.Keys.Order(StringComparer.Ordinal)]);

public sealed class ThresholdTypeValuesAttribute()
    : AllowedValuesAttribute([.. RuleWire.ThresholdTypes.Keys.Order(StringComparer.Ordinal)]);

public sealed class BaselineValuesAttribute()
    : AllowedValuesAttribute([.. RuleWire.Baselines.Keys.Order(StringComparer.Ordinal)]);

public sealed class RuleActionValuesAttribute()
    : AllowedValuesAttribute([.. RuleWire.Actions.Keys.Order(StringComparer.Ordinal)]);

public sealed class SecurityAlertTypeValuesAttribute()
    : AllowedValuesAttribute([.. SecurityAlertDefinition.All.Select(d => d.Type)]);
