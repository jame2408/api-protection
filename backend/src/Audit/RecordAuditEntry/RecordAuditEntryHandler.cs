using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.RecordAuditEntry;

/// <summary>Turns one domain event into one audit entry (audit-compliance.md §3.1).</summary>
public class RecordAuditEntryHandler(IAuditEntryRepository repository) : IRecordAuditEntryHandler
{
    public async Task<Result<RecordAuditEntryResponse, Failure>> HandleAsync(
        DomainEventEnvelope envelope, CancellationToken cancel = default)
    {
        if (AuditEventRules.NotAudited.Contains(envelope.EventType))
            return new RecordAuditEntryResponse(Recorded: false);

        if (!AuditEventRules.ByEventType.TryGetValue(envelope.EventType, out var rule))
            return FailureProvider.CreateFailure(RecordAuditEntryFailureCodes.UnknownEventType);

        // INV-3：沒有租戶的紀錄無法做查詢隔離，寧可進 DLQ 由人工處理。
        if (string.IsNullOrWhiteSpace(envelope.TenantId))
            return FailureProvider.CreateFailure(RecordAuditEntryFailureCodes.TenantIdMissing);

        // 投遞至少一次：以 eventId 去重，重複投遞視為成功。
        if (await repository.ExistsAsync(envelope.EventId, cancel))
            return new RecordAuditEntryResponse(Recorded: false);

        var (resourceType, resourceId) = rule.PayloadResource is var (type, idProperty)
            ? (type, envelope.Payload.GetProperty(idProperty).GetString()!)
            : (envelope.AggregateType, envelope.AggregateId);

        var appended = await repository.AppendAsync(
            new AuditEntry
            {
                EventId = envelope.EventId,
                TenantId = envelope.TenantId,
                ActorType = envelope.Actor.Type.ToString(),
                ActorId = envelope.Actor.Id,
                ActorName = envelope.Actor.Name,
                ActorAgent = envelope.Actor.Agent,
                Action = rule.Action,
                ResourceType = resourceType,
                ResourceId = resourceId,
                SnapshotBefore = rule.Before(envelope.Payload)?.ToJsonString(),
                SnapshotAfter = rule.After(envelope.Payload)?.ToJsonString(),
                Reason = rule.HasReason ? envelope.Payload.GetProperty("reason").GetString() : null,
                SourceIp = envelope.Context.SourceIp,
                UserAgent = envelope.Context.UserAgent,
                RequestId = envelope.Context.RequestId,
                OccurredAt = envelope.OccurredAt.ToUniversalTime(),
                CorrelationId = envelope.CorrelationId,
            },
            cancel);

        return new RecordAuditEntryResponse(appended);
    }
}
