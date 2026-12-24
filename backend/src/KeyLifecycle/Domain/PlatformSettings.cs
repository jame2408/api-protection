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
    private const int MinManagementRate = 60;
    private const int MaxManagementRate = 10_000;
    private const int MinHeavyRate = 5;
    private const int MaxHeavyRate = 1_000;
    // 下限 10：被擋下的匿名請求不記 TOKEN_REJECTED，太低會讓「偽造登入權杖」告警（5 分鐘 20 次）永遠到不了。
    private const int MinAnonymousRate = 10;
    private const int MaxAnonymousRate = 10_000;

    public static PlatformSettingsSnapshot Defaults { get; } = new(7, true, 90, 300, 30, 60);

    public int MaxGracePeriodDays { get; private set; }

    public bool SuspendedTenantBlocksKeys { get; private set; }

    public int SecurityEventRetentionDays { get; private set; }

    public int ManagementRequestsPerMinute { get; private set; }

    public int HeavyOperationsPerMinute { get; private set; }

    public int AnonymousRequestsPerMinute { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public string? UpdatedBy { get; private set; }

    /// <summary>The concurrency token; 0 before the row is first saved.</summary>
    public uint Version { get; private set; }

    private PlatformSettings() { }

    public static PlatformSettings CreateDefault()
    {
        var settings = new PlatformSettings { Id = PlatformId };
        settings.Apply(Defaults);

        return settings;
    }

    public static bool IsValid(PlatformSettingsSnapshot values)
        => values.MaxGracePeriodDays is >= 1 and <= MaxGraceDays
            && values.SecurityEventRetentionDays is >= MinRetentionDays and <= MaxRetentionDays
            && values.ManagementRequestsPerMinute is >= MinManagementRate and <= MaxManagementRate
            && values.HeavyOperationsPerMinute is >= MinHeavyRate and <= MaxHeavyRate
            && values.AnonymousRequestsPerMinute is >= MinAnonymousRate and <= MaxAnonymousRate;

    public PlatformSettingsSnapshot ToSnapshot() => new(
        MaxGracePeriodDays, SuspendedTenantBlocksKeys, SecurityEventRetentionDays,
        ManagementRequestsPerMinute, HeavyOperationsPerMinute, AnonymousRequestsPerMinute);

    /// <returns>False when nothing changes, in which case no event is raised.</returns>
    public bool Change(PlatformSettingsSnapshot values, Actor by, DateTimeOffset now)
    {
        var before = ToSnapshot();
        if (values == before)
            return false;

        Apply(values);
        UpdatedAt = now;
        UpdatedBy = by.Id;

        AddDomainEvent(new PlatformSettingsChanged(Guid.NewGuid(), now, PlatformId, before, values));
        return true;
    }

    private void Apply(PlatformSettingsSnapshot values)
    {
        MaxGracePeriodDays = values.MaxGracePeriodDays;
        SuspendedTenantBlocksKeys = values.SuspendedTenantBlocksKeys;
        SecurityEventRetentionDays = values.SecurityEventRetentionDays;
        ManagementRequestsPerMinute = values.ManagementRequestsPerMinute;
        HeavyOperationsPerMinute = values.HeavyOperationsPerMinute;
        AnonymousRequestsPerMinute = values.AnonymousRequestsPerMinute;
    }
}
