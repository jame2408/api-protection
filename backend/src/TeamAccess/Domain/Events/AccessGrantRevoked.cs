using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain.Events;

public record AccessGrantRevoked(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid GrantId,
    string TenantId,
    string Reason,
    Actor RevokedBy
) : IDomainEvent;
