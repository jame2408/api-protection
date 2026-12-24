namespace ApiKeyManagement.Monitoring.Domain;

public interface ISecurityAlertSettingsRepository
{
    /// <summary>Tracked; null until the settings are first saved.</summary>
    Task<SecurityAlertSettings?> FindAsync(CancellationToken cancel = default);

    void Add(SecurityAlertSettings settings);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
