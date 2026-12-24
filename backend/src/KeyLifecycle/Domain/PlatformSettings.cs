using ApiKeyManagement.KeyLifecycle.Domain.Events;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>A single row; absent until an administrator first changes a default.</summary>
public class PlatformSettings : AggregateRoot<string>
{
    /// <summary>The row's key, and the audit tenant of its changes: tenant ids are GUIDs.</summary>
    public const string PlatformId = "platform";

    private const int MaxGraceDays = 365;
    private const int MinRetentionDays = 7;
    private const int MaxRetentionDays = 365;

    public static PlatformSettingsSnapshot Defaults { get; } = new(7, true, 90);

    public int MaxGracePeriodDays { get; private set; }

    public bool SuspendedTenantBlocksKeys { get; private set; }

    public int SecurityEventRetentionDays { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public string? UpdatedBy { get; private set; }

    /// <summary>The concurrency token; 0 before the row is first saved.</summary>
    public uint Version { get; private set; }

    private PlatformSettings() { }

    public static PlatformSettings CreateDefault() => new()
    {
        Id = PlatformId,
        MaxGracePeriodDays = Defaults.MaxGracePeriodDays,
        SuspendedTenantBlocksKeys = Defaults.SuspendedTenantBlocksKeys,
        SecurityEventRetentionDays = Defaults.SecurityEventRetentionDays,
    };

    public static bool IsValid(PlatformSettingsSnapshot values)
        => values.MaxGracePeriodDays is >= 1 and <= MaxGraceDays
            && values.SecurityEventRetentionDays is >= MinRetentionDays and <= MaxRetentionDays;

    public PlatformSettingsSnapshot ToSnapshot()
        => new(MaxGracePeriodDays, SuspendedTenantBlocksKeys, SecurityEventRetentionDays);

    /// <returns>False when nothing changes, in which case no event is raised.</returns>
    public bool Change(PlatformSettingsSnapshot values, Actor by, DateTimeOffset now)
    {
        var before = ToSnapshot();
        if (values == before)
            return false;

        MaxGracePeriodDays = values.MaxGracePeriodDays;
        SuspendedTenantBlocksKeys = values.SuspendedTenantBlocksKeys;
        SecurityEventRetentionDays = values.SecurityEventRetentionDays;
        UpdatedAt = now;
        UpdatedBy = by.Id;

        AddDomainEvent(new PlatformSettingsChanged(Guid.NewGuid(), now, PlatformId, before, values));
        return true;
    }
}
