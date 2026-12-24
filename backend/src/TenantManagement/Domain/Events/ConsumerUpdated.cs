using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.Domain.Events;

public record ConsumerUpdated(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string ConsumerId,
    ConsumerDetails Before,
    ConsumerDetails After
) : IDomainEvent;
