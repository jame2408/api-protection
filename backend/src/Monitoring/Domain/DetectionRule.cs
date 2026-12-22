using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain;

public enum RuleAction { Lock, Notify }

/// <summary>Platform-wide detection rule (not tenant-scoped).</summary>
public class DetectionRule : Entity<Guid>
{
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
        => new(Guid.NewGuid(), name, condition, action, cooldown, now);

    public void SetActive(bool isActive) => IsActive = isActive;

    public void Update(RuleCondition? condition, RuleAction? action, TimeSpan? cooldown)
    {
        Condition = condition ?? Condition;
        Action = action ?? Action;
        Cooldown = cooldown ?? Cooldown;
    }
}
