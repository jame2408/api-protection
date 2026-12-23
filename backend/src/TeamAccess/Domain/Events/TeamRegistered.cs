using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain.Events;

public record TeamRegistered(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid TeamId,
    string TenantId,
    string Name,
    string ConsumerId,
    IReadOnlyList<string> AdminSubjects
) : IDomainEvent;
