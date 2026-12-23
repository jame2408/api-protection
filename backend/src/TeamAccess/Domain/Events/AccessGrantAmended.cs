using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain.Events;

public record AccessGrantAmended(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid GrantId,
    string TenantId,
    IReadOnlyList<string> PreviousScopes,
    IReadOnlyList<string> Scopes,
    Actor ApprovedBy
) : IDomainEvent;
