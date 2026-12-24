using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.Domain.Events;

public record ConsumerRegistered(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string ConsumerId,
    string TenantId,
    string Name,
    string Description
) : IDomainEvent;
