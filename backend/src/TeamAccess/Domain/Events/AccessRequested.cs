using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.TeamAccess.Domain.Events;

public record AccessRequested(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid GrantId,
    string TenantId,
    Guid ProviderTeamId,
    Guid ConsumerTeamId,
    IReadOnlyList<string> Scopes,
    string Justification
) : IDomainEvent;
