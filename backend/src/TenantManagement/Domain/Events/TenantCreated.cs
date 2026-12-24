using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.Domain.Events;

public record TenantCreated(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string TenantId,
    string Name
) : ITenantScopedEvent;
