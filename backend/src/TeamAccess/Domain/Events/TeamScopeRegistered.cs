using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain.Events;

public record TeamScopeRegistered(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid TeamId,
    string TenantId,
    string Scope
) : IDomainEvent;
