using ApiKeyManagement.Audit.Domain.Events;
using ApiKeyManagement.SharedKernel.Domain;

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

/// <summary>
/// One piece of a file. Every attempt writes a file of its own, so that attempts never touch each other's
/// pieces; the job names the one that counts.
/// </summary>
public sealed class AuditExportChunk
{
    public Guid FileId { get; init; }
    public Guid JobId { get; init; }
    public int Sequence { get; init; }
    public string Content { get; init; } = string.Empty;
}

/// <summary>An asynchronous export request; its file is stored as <see cref="AuditExportChunk"/>s.</summary>
public sealed class AuditExportJob : IHasDomainEvents
{
    private readonly List<IDomainEvent> _domainEvents = [];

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

    /// <summary>The finished file; null until the job completes.</summary>
    public Guid? FileId { get; private set; }

    public int ChunkCount { get; private set; }

    public int FailedAttempts { get; private set; }

    /// <summary>Why a <see cref="AuditExportStatus.Failed"/> job was given up; shown to the requester.</summary>
    public string? FailureReason { get; private set; }

    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents;

    public void ClearDomainEvents() => _domainEvents.Clear();

    /// <summary>Puts the request itself on the audit trail; call once, before the job is first saved.</summary>
    public void RecordRequest()
        => _domainEvents.Add(new AuditExportRequested(
            Guid.NewGuid(), CreatedAt, TimeFrom, TimeTo, Format.ToString()));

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

    public void Complete(Guid fileId, int chunkCount, DateTimeOffset now)
    {
        FileId = fileId;
        ChunkCount = chunkCount;
        CompletedAt = now;
        Status = AuditExportStatus.Completed;
    }
}
