namespace ApiKeyManagement.Infrastructure.Persistence;

/// <summary>
/// Transactional outbox row: the authoritative, durable record of a domain event,
/// harvested in the same transaction as the aggregate's own state change
/// (see <see cref="AppDbContext.SaveChangesAsync"/>). ADR-020 §1, extended by ADR-032 §1.
/// Envelope fields are nullable because rows written before ADR-032 may not have them.
/// </summary>
public class OutboxMessage
{
    public Guid EventId { get; init; }
    public string EventType { get; init; } = string.Empty;
    public string AggregateId { get; init; } = string.Empty;
    public DateTimeOffset OccurredAt { get; init; }
    public string Payload { get; init; } = string.Empty;
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? ProcessedAt { get; set; }

    /// <summary>Publish order and the envelope's <c>version</c>.</summary>
    public long Sequence { get; init; }

    public string? AggregateType { get; init; }
    public string? TenantId { get; init; }

    /// <summary>JSON of the envelope's actor.</summary>
    public string? Actor { get; init; }

    public Guid? CorrelationId { get; init; }
    public Guid? CausationId { get; init; }

    /// <summary>JSON of the envelope's context (sourceIp / userAgent / requestId).</summary>
    public string? Context { get; init; }

    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? DeadLetteredAt { get; set; }

    /// <summary>Set after a failed publish; the queue waits until then.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }
}
