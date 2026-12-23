using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess;

/// <summary>Fields the caller may not see are null (detailed-design §6).</summary>
public record TeamView(
    Guid TeamId,
    string TenantId,
    string Name,
    string? ConsumerId,
    IReadOnlyList<string>? AdminSubjects,
    bool IsAdmin,
    DateTimeOffset CreatedAt)
{
    public static TeamView Full(Team team, bool isAdmin)
        => new(team.Id, team.TenantId, team.Name, team.ConsumerId, team.AdminSubjects, isAdmin, team.CreatedAt);
}
