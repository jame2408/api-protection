using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain.Events;

public record AccessGrantAmendmentRejected(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid GrantId,
    string TenantId,
    IReadOnlyList<string> RejectedScopes,
    string Reason,
    Actor RejectedBy
) : IDomainEvent;
