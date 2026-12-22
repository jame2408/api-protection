namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>
/// Last successful use of a key, written in batches from validation telemetry. Deliberately not
/// part of <see cref="ApiKey"/>: touching the key row would change its concurrency token, so a busy
/// key could not be revoked or locked without conflicts.
/// </summary>
public class ApiKeyUsage
{
    public Guid KeyId { get; private set; }
    public DateTimeOffset LastUsedAt { get; private set; }

    // EF Core
    private ApiKeyUsage() { }
}
