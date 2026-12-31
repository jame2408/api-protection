using System.Security.Claims;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.TeamAccess;

/// <summary>Who is reading, deciding which teams' fields and grants are visible.</summary>
public record Viewer(string Subject, bool SeesAll, string? ConsumerId)
{
    private static readonly string[] RolesThatSeeAll = ["TenantAdmin", "PlatformAdmin", "SecurityAdmin"];

    public static Viewer From(ClaimsPrincipal user) => new(
        Actor.FromClaims(user).Id,
        RolesThatSeeAll.Any(user.IsInRole),
        user.FindFirst("consumerId")?.Value);

    /// <summary>The team is the viewer's own: they administer it or belong to its consumer.</summary>
    public bool BelongsTo(Team team) => team.IsAdmin(Subject) || team.ConsumerId == ConsumerId;
}
