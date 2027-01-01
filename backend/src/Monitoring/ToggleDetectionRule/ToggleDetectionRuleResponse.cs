namespace ApiKeyManagement.Monitoring.ToggleDetectionRule;

// api-spec.md §3.4.4.
public record ToggleDetectionRuleResponse(Guid RuleId, string Name, bool IsActive);
