using ApiKeyManagement.Monitoring.Domain;

namespace ApiKeyManagement.Monitoring.CreateDetectionRule;

public record CreateDetectionRuleCommand(
    string? Name, RuleConditionInput? Condition, string? Action, string? Cooldown);
