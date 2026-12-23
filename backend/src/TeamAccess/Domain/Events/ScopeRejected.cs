using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain.Events;

public record ScopeRejected(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid TeamId,
    string TenantId,
    string Scope,
    string Reason
) : IDomainEvent;
