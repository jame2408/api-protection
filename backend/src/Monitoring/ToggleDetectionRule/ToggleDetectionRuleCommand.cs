namespace ApiKeyManagement.Monitoring.ToggleDetectionRule;

public record ToggleDetectionRuleCommand(Guid RuleId, bool? IsActive);
