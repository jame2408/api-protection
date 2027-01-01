namespace ApiKeyManagement.Audit.Domain;

/// <summary>
/// One row of the security event log: the occurrences within one minute that share every dimension.
/// Empty strings stand for "not known".
/// </summary>
public sealed class SecurityEventRecord
{
    public Guid EventId { get; init; }
    public string Type { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public string SourceIp { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public string TenantId { get; init; } = string.Empty;
    public string TargetTenantId { get; init; } = string.Empty;
    public Guid? KeyId { get; init; }
    public string Method { get; init; } = string.Empty;
    public string Route { get; init; } = string.Empty;
    public string UserAgent { get; init; } = string.Empty;

    /// <summary>Null on rows written before the column, empty when no AI agent was involved.</summary>
    public string? Agent { get; init; }

    public long Count { get; init; }
    public DateTimeOffset FirstSeenAt { get; init; }
    public DateTimeOffset LastSeenAt { get; init; }
}
