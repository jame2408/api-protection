using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain.Events;

public record AlertResolved(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid KeyId,
    string PreviousStatus,
    string Resolution
) : IDomainEvent;
