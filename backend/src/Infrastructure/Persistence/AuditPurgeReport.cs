namespace ApiKeyManagement.Infrastructure.Persistence;

/// <summary>An <c>AUDIT_PURGED</c> entry that has been reported as going beyond the retention.</summary>
public class AuditPurgeReport
{
    public Guid EventId { get; init; }

    public DateTimeOffset ReportedAt { get; init; }
}
