using System.Security.Claims;

namespace ApiKeyManagement.SharedWeb;

public static class ConsumerRestriction
{
    /// <summary>
    /// The consumer whose own keys the actor is limited to, or null when the role is unrestricted.
    /// The role decides, not the claim's presence: a Consumer without <c>consumerId</c> gets an
    /// empty id that owns nothing (ADR-033 §2.3).
    /// </summary>
    public static string? RestrictedConsumerId(this ClaimsPrincipal user)
        => user.IsInRole("Consumer") ? user.FindFirst("consumerId")?.Value ?? string.Empty : null;
}
