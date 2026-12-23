using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain.Events;

/// <param name="TeamId">The new owner, or the previous one when the scope was reclaimed.</param>
public record ScopeOwnerChanged(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid TeamId,
    string TenantId,
    string Scope,
    Guid? PreviousOwnerTeamId,
    Guid? OwnerTeamId
) : IDomainEvent;
