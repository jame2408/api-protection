using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Domain.Events;

public record KeySuspended(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid KeyId,
    Actor SuspendedBy,
    string Reason,
    string? PreviousStatus = null,
    // 加欄位之前寫入的事件沒有這個值。
    bool? BySecurity = null
) : IDomainEvent;
