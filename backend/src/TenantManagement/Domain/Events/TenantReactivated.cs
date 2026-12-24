using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.Domain.Events;

public record TenantReactivated(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string TenantId
) : ITenantScopedEvent;
