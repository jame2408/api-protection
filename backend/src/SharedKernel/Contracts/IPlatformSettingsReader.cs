namespace ApiKeyManagement.SharedKernel.Contracts;

public sealed record PlatformSettingsSnapshot(
    int MaxGracePeriodDays, bool SuspendedTenantBlocksKeys, int SecurityEventRetentionDays);

public interface IPlatformSettingsReader
{
    Task<PlatformSettingsSnapshot> ReadAsync(CancellationToken cancel = default);
}
