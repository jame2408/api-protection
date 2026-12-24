namespace ApiKeyManagement.Monitoring.Domain.Events;

/// <summary>A rule in its wire form (api-spec.md §3.4).</summary>
public record DetectionRuleSnapshot(
    string Name, string Metric, string Window, string Operator, ThresholdInput Threshold, string Action,
    string Cooldown, bool IsActive);
