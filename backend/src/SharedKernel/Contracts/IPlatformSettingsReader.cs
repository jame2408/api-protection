namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>The platform-wide settings an administrator can change at run time.</summary>
/// <remarks>The three per-minute limits apply to the management API, on each replica separately.</remarks>
public record PlatformSettingsSnapshot(
    int MaxGracePeriodDays,
    bool SuspendedTenantBlocksKeys,
    int SecurityEventRetentionDays,
    int ManagementRequestsPerMinute,
    int HeavyOperationsPerMinute,
    int AnonymousRequestsPerMinute,
    int MaxKeyValidityDaysProduction,
    int MaxKeyValidityDaysSandbox,
    int KeyExpiryNoticeDays,
    int UnusedKeyNoticeDays,
    bool SuspendUnusedKeys,
    int AuditRetentionDays);

public interface IPlatformSettingsReader
{
    /// <returns>The defaults until an administrator has saved the settings.</returns>
    Task<PlatformSettingsSnapshot> ReadAsync(CancellationToken cancel = default);
}
