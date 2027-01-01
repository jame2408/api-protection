using System.Security.Claims;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.AspNetCore.Builder;

namespace ApiKeyManagement.SharedWeb;

/// <summary>Marks an endpoint an AI agent may call for its user (ADR-062 §2).</summary>
public sealed class AllowsAgentsMetadata
{
    public static readonly AllowsAgentsMetadata Instance = new();
}

public static class AgentAccessExtensions
{
    public static TBuilder AllowAgents<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(AllowsAgentsMetadata.Instance);

    /// <summary>Whether an AI agent is acting for the user; only the host's authentication says so.</summary>
    public static bool IsAgent(this ClaimsPrincipal user)
        => user.FindFirst(Actor.AgentClaim) is not null;
}
