using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain.Events;

public record ScopeApproved(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid TeamId,
    string TenantId,
    string Scope,
    bool RequiresSignature
) : IDomainEvent;
