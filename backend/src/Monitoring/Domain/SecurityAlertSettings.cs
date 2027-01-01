using ApiKeyManagement.Monitoring.Domain.Events;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain;

public sealed record SecurityAlertRule(
    [property: SecurityAlertTypeValues] string Type, bool Enabled, int Threshold, int WindowMinutes);

/// <summary>A single row; absent until an administrator first changes a default.</summary>
public class SecurityAlertSettings : AggregateRoot<string>
{
    /// <summary>The row's key, and the audit tenant of its changes: tenant ids are GUIDs.</summary>
    public const string PlatformId = "platform";

    private const int DefaultCooldownMinutes = 60;
    private const int MinCooldownMinutes = 5;
    private const int MaxMinutes = 1440;
    private const int MaxThreshold = 100_000;

    public int CooldownMinutes { get; private set; }

    private IReadOnlyList<SecurityAlertRule> _rules = [];

    /// <summary>Every type: one missing from what was stored, as an older replica writes it, has its defaults.</summary>
    public IReadOnlyList<SecurityAlertRule> Rules
    {
        get => _rules.Count == SecurityAlertDefinition.All.Count ? _rules : Complete(_rules);
        private set => _rules = value;
    }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public string? UpdatedBy { get; private set; }

    /// <summary>The concurrency token; 0 before the row is first saved.</summary>
    public uint Version { get; private set; }

    private SecurityAlertSettings() { }

    public static SecurityAlertSettings CreateDefault() => new()
    {
        Id = PlatformId,
        CooldownMinutes = DefaultCooldownMinutes,
        Rules = Complete([]),
    };

    private static List<SecurityAlertRule> Complete(IReadOnlyList<SecurityAlertRule> stored)
        => SecurityAlertDefinition.All
            .Select(d => stored.FirstOrDefault(r => r.Type == d.Type)
                         ?? new SecurityAlertRule(d.Type, true, d.DefaultThreshold, d.DefaultWindowMinutes))
            .ToList();

    /// <summary>Every type exactly once, within range.</summary>
    public static bool IsValid(int cooldownMinutes, IReadOnlyList<SecurityAlertRule> rules)
        => cooldownMinutes is >= MinCooldownMinutes and <= MaxMinutes
            && rules.Count == SecurityAlertDefinition.All.Count
            && SecurityAlertDefinition.All.All(d => rules.Any(r => r.Type == d.Type))
            && rules.All(r => r.Threshold is >= 1 and <= MaxThreshold && r.WindowMinutes is >= 1 and <= MaxMinutes);

    /// <returns>False when nothing changes.</returns>
    public bool Change(
        int cooldownMinutes, IReadOnlyList<SecurityAlertRule> rules, Actor by, DateTimeOffset now)
    {
        var ordered = SecurityAlertDefinition.All.Select(d => rules.Single(r => r.Type == d.Type)).ToList();
        if (cooldownMinutes == CooldownMinutes && ordered.SequenceEqual(Rules))
            return false;

        var before = new AlertSettingsSnapshot(CooldownMinutes, Rules);
        CooldownMinutes = cooldownMinutes;
        Rules = ordered;
        UpdatedAt = now;
        UpdatedBy = by.Id;
        AddDomainEvent(new SecurityAlertSettingsChanged(
            Guid.NewGuid(), now, PlatformId, before, new AlertSettingsSnapshot(CooldownMinutes, Rules)));
        return true;
    }
}
