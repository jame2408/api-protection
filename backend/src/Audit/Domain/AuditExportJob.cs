namespace ApiKeyManagement.Audit.Domain;

public enum AuditExportStatus
{
    Processing,
    Completed
}

public enum AuditExportFormat
{
    Json,
    Csv
}

/// <summary>An asynchronous export request and, once processed, its file.</summary>
public sealed class AuditExportJob
{
    public Guid Id { get; init; }
    public string TenantId { get; init; } = string.Empty;
    public DateTimeOffset TimeFrom { get; init; }
    public DateTimeOffset TimeTo { get; init; }
    public AuditExportFormat Format { get; init; }
    public string RequestedBy { get; init; } = string.Empty;
    public DateTimeOffset CreatedAt { get; init; }
    public AuditExportStatus Status { get; private set; } = AuditExportStatus.Processing;
    public DateTimeOffset? CompletedAt { get; private set; }
    public string? Content { get; private set; }

    public void Complete(string content, DateTimeOffset now)
    {
        Content = content;
        CompletedAt = now;
        Status = AuditExportStatus.Completed;
    }
}
