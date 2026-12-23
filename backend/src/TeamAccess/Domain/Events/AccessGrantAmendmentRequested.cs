using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain.Events;

public record AccessGrantAmendmentRequested(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid GrantId,
    string TenantId,
    IReadOnlyList<string> Scopes,
    IReadOnlyList<string> PendingScopes
) : IDomainEvent;
