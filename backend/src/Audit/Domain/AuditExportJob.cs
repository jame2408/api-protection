namespace ApiKeyManagement.Audit.Domain;

public enum AuditExportStatus
{
    Processing,
    Completed,
    Failed,
    Expired
}

public enum AuditExportFormat
{
    Json,
    Csv
}

/// <summary>An asynchronous export request and, once processed, its file.</summary>
public sealed class AuditExportJob
{
    /// <summary>Unfinished jobs one tenant may hold at a time.</summary>
    public const int MaxProcessingPerTenant = 3;

    /// <summary>How long a produced file stays downloadable before the job turns Expired.</summary>
    public static readonly TimeSpan ContentRetention = TimeSpan.FromDays(7);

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

    public int FailedAttempts { get; private set; }

    /// <summary>Why a <see cref="AuditExportStatus.Failed"/> job was given up; shown to the requester.</summary>
    public string? FailureReason { get; private set; }

    public void Fail(string reason, DateTimeOffset now)
    {
        FailureReason = reason;
        CompletedAt = now;
        Status = AuditExportStatus.Failed;
    }

    /// <summary>Counts one failed attempt and gives up after <paramref name="maxAttempts"/>.</summary>
    public void RecordFailedAttempt(int maxAttempts, string reason, DateTimeOffset now)
    {
        FailedAttempts++;
        if (FailedAttempts >= maxAttempts)
            Fail(reason, now);
    }

    public void Complete(string content, DateTimeOffset now)
    {
        Content = content;
        CompletedAt = now;
        Status = AuditExportStatus.Completed;
    }
}
