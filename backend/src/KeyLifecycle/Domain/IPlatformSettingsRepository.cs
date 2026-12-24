namespace ApiKeyManagement.KeyLifecycle.Domain;

public interface IPlatformSettingsRepository
{
    /// <summary>Tracked; null until the settings are first saved.</summary>
    Task<PlatformSettings?> FindAsync(CancellationToken cancel = default);

    void Add(PlatformSettings settings);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
