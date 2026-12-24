namespace ApiKeyManagement.Audit.Domain;

/// <param name="TenantId">Matches the caller's tenant or the tenant that was reached for.</param>
public sealed record SecurityEventFilter(
    string? Type, string? Subject, string? SourceIp, string? TenantId, DateTimeOffset? From, DateTimeOffset? To);

public interface ISecurityEventRepository
{
    /// <summary>Newest first, by when the row was first seen.</summary>
    Task<IReadOnlyList<SecurityEventRecord>> SearchAsync(
        SecurityEventFilter filter, AuditCursor? after, int take, CancellationToken cancel = default);
}
