using ApiKeyManagement.Monitoring.Domain.Events;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain;

public enum RuleAction { Lock, Notify }

/// <summary>Platform-wide detection rule (not tenant-scoped).</summary>
public class DetectionRule : AggregateRoot<Guid>
{
    private const string PlatformTenantId = "platform";

    public string Name { get; private set; } = string.Empty;

    public RuleCondition Condition { get; private set; } = null!;

    public RuleAction Action { get; private set; }

    public TimeSpan Cooldown { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    private DetectionRule() { }

    private DetectionRule(
        Guid ruleId, string name, RuleCondition condition, RuleAction action, TimeSpan cooldown,
        DateTimeOffset createdAt) : base(ruleId)
    {
        Name = name;
        Condition = condition;
        Action = action;
        Cooldown = cooldown;
        IsActive = true;
        CreatedAt = createdAt;
    }

    public static DetectionRule Create(
        string name, RuleCondition condition, RuleAction action, TimeSpan cooldown, DateTimeOffset now)
    {
        var rule = new DetectionRule(Guid.NewGuid(), name, condition, action, cooldown, now);
        rule.AddDomainEvent(new DetectionRuleCreated(Guid.NewGuid(), now, rule.Snapshot(), PlatformTenantId));

        return rule;
    }

    public void SetActive(bool isActive, DateTimeOffset now)
    {
        AddDomainEvent(new DetectionRuleToggled(Guid.NewGuid(), now, IsActive, isActive, PlatformTenantId));
        IsActive = isActive;
    }

    public void Update(RuleCondition? condition, RuleAction? action, TimeSpan? cooldown, DateTimeOffset now)
    {
        var before = Snapshot();
        Condition = condition ?? Condition;
        Action = action ?? Action;
        Cooldown = cooldown ?? Cooldown;
        AddDomainEvent(new DetectionRuleUpdated(Guid.NewGuid(), now, before, Snapshot(), PlatformTenantId));
    }

    private DetectionRuleSnapshot Snapshot()
    {
        var threshold = Condition.Threshold;

        return new(
            Name,
            RuleWire.NameOf(RuleWire.Metrics, Condition.Metric),
            RuleWire.Format(Condition.Window),
            RuleWire.NameOf(RuleWire.Operators, Condition.Operator),
            new ThresholdInput(
                RuleWire.NameOf(RuleWire.ThresholdTypes, threshold.Type),
                threshold.Value,
                threshold.Multiplier,
                threshold.Baseline is { } baseline ? RuleWire.NameOf(RuleWire.Baselines, baseline) : null),
            RuleWire.NameOf(RuleWire.Actions, Action),
            RuleWire.Format(Cooldown),
            IsActive);
    }
}
