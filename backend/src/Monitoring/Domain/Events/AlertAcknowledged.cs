using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain.Events;

public record AlertAcknowledged(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid KeyId
) : IDomainEvent;
