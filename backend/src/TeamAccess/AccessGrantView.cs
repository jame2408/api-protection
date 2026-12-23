using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess;

public record AccessGrantView(
    Guid GrantId,
    string TenantId,
    Guid ProviderTeamId,
    string ProviderTeamName,
    Guid ConsumerTeamId,
    string ConsumerTeamName,
    string ConsumerId,
    IReadOnlyList<string> Scopes,
    IReadOnlyList<string>? PendingScopes,
    AccessGrantStatus Status,
    string Justification,
    string? DecisionReason,
    bool IsProviderAdmin,
    bool IsConsumerAdmin,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static AccessGrantView From(AccessGrant grant, Team provider, Team consumer, string subject) => new(
        grant.Id,
        grant.TenantId,
        provider.Id,
        provider.Name,
        consumer.Id,
        consumer.Name,
        grant.ConsumerId,
        grant.Scopes,
        grant.PendingScopes,
        grant.Status,
        grant.Justification,
        grant.DecisionReason,
        provider.IsAdmin(subject),
        consumer.IsAdmin(subject),
        grant.CreatedAt,
        grant.UpdatedAt);
}
