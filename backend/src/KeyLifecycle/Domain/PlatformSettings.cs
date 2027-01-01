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
    // 下限與資料庫清除函式寫死的 365 天一致：更短的值函式不會執行。
    private const int MinAuditRetentionDays = 365;
    private const int MaxAuditRetentionDays = 3650;
    private const int MinManagementRate = 60;
    private const int MaxManagementRate = 10_000;
    private const int MinHeavyRate = 5;
    private const int MaxHeavyRate = 1_000;
    // 下限 10：登入失敗的回報也走匿名額度，太低會讓正常的登入問題都沒有紀錄。
    private const int MinAnonymousRate = 10;
    private const int MaxAnonymousRate = 10_000;

    private const int MaxExpiryNoticeDays = 90;
    private const int MinUnusedNoticeDays = 7;
    private const int MaxUnusedNoticeDays = 365;

    public static PlatformSettingsSnapshot Defaults { get; } = new(
        MaxGracePeriodDays: 7,
        SuspendedTenantBlocksKeys: true,
        SecurityEventRetentionDays: 365,
        ManagementRequestsPerMinute: 300,
        HeavyOperationsPerMinute: 30,
        AnonymousRequestsPerMinute: 60,
        MaxKeyValidityDaysProduction: 180,
        MaxKeyValidityDaysSandbox: 90,
        KeyExpiryNoticeDays: 30,
        UnusedKeyNoticeDays: 90,
        SuspendUnusedKeys: false,
        AuditRetentionDays: 1095);

    public int MaxGracePeriodDays { get; private set; }

    public bool SuspendedTenantBlocksKeys { get; private set; }

    public int SecurityEventRetentionDays { get; private set; }

    public int ManagementRequestsPerMinute { get; private set; }

    public int HeavyOperationsPerMinute { get; private set; }

    public int AnonymousRequestsPerMinute { get; private set; }

    public int MaxKeyValidityDaysProduction { get; private set; }

    public int MaxKeyValidityDaysSandbox { get; private set; }

    /// <summary>0 turns the notice off.</summary>
    public int KeyExpiryNoticeDays { get; private set; }

    /// <summary>0 turns the notice off, and with it the suspension.</summary>
    public int UnusedKeyNoticeDays { get; private set; }

    public bool SuspendUnusedKeys { get; private set; }

    public int AuditRetentionDays { get; private set; }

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
            && values.AuditRetentionDays is >= MinAuditRetentionDays and <= MaxAuditRetentionDays
            && values.ManagementRequestsPerMinute is >= MinManagementRate and <= MaxManagementRate
            && values.HeavyOperationsPerMinute is >= MinHeavyRate and <= MaxHeavyRate
            && values.AnonymousRequestsPerMinute is >= MinAnonymousRate and <= MaxAnonymousRate
            && values.MaxKeyValidityDaysProduction >= 1
            && values.MaxKeyValidityDaysProduction <= ApiKey.GetMaxValidityDays()
            && values.MaxKeyValidityDaysSandbox >= 1
            && values.MaxKeyValidityDaysSandbox <= ApiKey.GetMaxValidityDays()
            && values.KeyExpiryNoticeDays is >= 0 and <= MaxExpiryNoticeDays
            && values.UnusedKeyNoticeDays is 0 or (>= MinUnusedNoticeDays and <= MaxUnusedNoticeDays);

    public PlatformSettingsSnapshot ToSnapshot() => new(
        MaxGracePeriodDays, SuspendedTenantBlocksKeys, SecurityEventRetentionDays,
        ManagementRequestsPerMinute, HeavyOperationsPerMinute, AnonymousRequestsPerMinute,
        MaxKeyValidityDaysProduction, MaxKeyValidityDaysSandbox, KeyExpiryNoticeDays, UnusedKeyNoticeDays,
        SuspendUnusedKeys, AuditRetentionDays);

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
        MaxKeyValidityDaysProduction = values.MaxKeyValidityDaysProduction;
        MaxKeyValidityDaysSandbox = values.MaxKeyValidityDaysSandbox;
        KeyExpiryNoticeDays = values.KeyExpiryNoticeDays;
        UnusedKeyNoticeDays = values.UnusedKeyNoticeDays;
        SuspendUnusedKeys = values.SuspendUnusedKeys;
        AuditRetentionDays = values.AuditRetentionDays;
    }
}
