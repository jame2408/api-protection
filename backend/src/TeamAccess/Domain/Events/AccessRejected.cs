using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain.Events;

public record AccessRejected(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid GrantId,
    string TenantId,
    string Reason,
    Actor RejectedBy
) : IDomainEvent;
