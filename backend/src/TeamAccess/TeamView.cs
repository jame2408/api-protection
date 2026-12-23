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
    public static TeamView For(Team team, Viewer viewer)
    {
        var isAdmin = team.IsAdmin(viewer.Subject);

        return new TeamView(
            team.Id,
            team.TenantId,
            team.Name,
            viewer.SeesAll || viewer.BelongsTo(team) ? team.ConsumerId : null,
            viewer.SeesAll || isAdmin ? team.AdminSubjects : null,
            isAdmin,
            team.CreatedAt);
    }

    public static TeamView Full(Team team, bool isAdmin)
        => new(team.Id, team.TenantId, team.Name, team.ConsumerId, team.AdminSubjects, isAdmin, team.CreatedAt);
}
