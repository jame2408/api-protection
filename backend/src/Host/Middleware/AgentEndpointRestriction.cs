using System.Security.Claims;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// An AI agent acts for a tenant administrator or a consumer only, and reaches only the endpoints marked
/// <see cref="AgentAccessExtensions.AllowAgents"/> (ADR-062 §2); one added without the mark is closed to it.
/// Runs before authorization.
/// </summary>
public sealed class AgentEndpointRestriction : IMiddleware
{
    // 反向列舉：新角色忘了登記時，AI 不能代表它。
    private static readonly string[] DelegableRoles = ["TenantAdmin", "Consumer"];

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        // 沒有對到端點的路徑交給後面回 404。
        if (!context.User.IsAgent()
            || context.GetEndpoint() is not { } endpoint
            || (endpoint.Metadata.GetMetadata<AllowsAgentsMetadata>() is not null
                && ActsForADelegableRole(context.User)))
        {
            await next(context);
            return;
        }

        await ApiProblem.FromFailure(FailureProvider.CreateFailure(ApiProblem.AgentNotAllowedCode), context)
            .ExecuteAsync(context);
    }

    // 混有其他角色時不放行。
    private static bool ActsForADelegableRole(ClaimsPrincipal user)
    {
        var roles = user.FindAll("role").ToList();

        return roles.Count > 0
               && roles.TrueForAll(role => DelegableRoles.Contains(role.Value, StringComparer.Ordinal));
    }
}
