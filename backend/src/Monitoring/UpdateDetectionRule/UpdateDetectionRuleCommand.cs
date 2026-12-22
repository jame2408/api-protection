using ApiKeyManagement.Monitoring.Domain;

namespace ApiKeyManagement.Monitoring.UpdateDetectionRule;

/// <summary>Partial update: a null field keeps its current value.</summary>
public record UpdateDetectionRuleCommand(
    Guid RuleId, RuleConditionInput? Condition, string? Action, string? Cooldown);
