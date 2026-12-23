using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain.Events;

public record AccessApproved(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid GrantId,
    string TenantId,
    IReadOnlyList<string> Scopes,
    Actor ApprovedBy
) : IDomainEvent;
