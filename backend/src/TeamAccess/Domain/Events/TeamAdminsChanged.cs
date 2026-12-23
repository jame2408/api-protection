using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain.Events;

public record TeamAdminsChanged(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid TeamId,
    string TenantId,
    IReadOnlyList<string> PreviousAdminSubjects,
    IReadOnlyList<string> AdminSubjects
) : IDomainEvent;
