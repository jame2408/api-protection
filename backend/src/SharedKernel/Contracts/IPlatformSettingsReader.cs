namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>The platform-wide settings an administrator can change at run time.</summary>
public record PlatformSettingsSnapshot(
    int MaxGracePeriodDays, bool SuspendedTenantBlocksKeys, int SecurityEventRetentionDays);

public interface IPlatformSettingsReader
{
    /// <returns>The defaults until an administrator has saved the settings.</returns>
    Task<PlatformSettingsSnapshot> ReadAsync(CancellationToken cancel = default);
}
