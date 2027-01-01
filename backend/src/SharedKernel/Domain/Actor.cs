using System.Security.Claims;
using System.Text.Json.Serialization;

namespace ApiKeyManagement.SharedKernel.Domain;

// ADR-024 §3: Actor identifies who triggered a control-plane action (User or System),
// threaded explicitly endpoint -> Command -> handler -> domain -> event (no ambient context).
// Only System.Security.Claims (BCL) is referenced here — SharedKernel must not pick up an
// ASP.NET Core package dependency just to map claims.
public enum ActorType
{
    User,
    System
}

/// <param name="Agent">The AI agent acting for this user (ADR-062 §4); null, and not written, without one.</param>
public record Actor(
    ActorType Type,
    string Id,
    string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Agent = null)
{
    /// <summary>The claim this host adds to an AI agent's principal: the client acting for the user (ADR-062).</summary>
    public const string AgentClaim = "agent";

    // ADR-024 §2: a machine role identifies the internal System actor; every other role maps
    // to User. `name` claim is optional display name, falling back to `sub` when absent.
    public static Actor FromClaims(ClaimsPrincipal principal)
    {
        var id = principal.FindFirst("sub")?.Value ?? string.Empty;
        var role = principal.FindFirst("role")?.Value;
        var type = role is not null && MachineRoles.All.Contains(role) ? ActorType.System : ActorType.User;
        var name = principal.FindFirst("name")?.Value ?? id;

        return new Actor(type, id, name, principal.FindFirst(AgentClaim)?.Value);
    }
}
