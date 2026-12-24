using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TenantManagement.Domain.Events;

public record TenantSuspended(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string TenantId,
    string Reason
) : ITenantScopedEvent;
