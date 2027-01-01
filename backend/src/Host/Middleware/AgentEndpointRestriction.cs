using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// An AI agent reaches only the endpoints marked <see cref="AgentAccessExtensions.AllowAgents"/>
/// (ADR-062 §2); one added without the mark is closed to it. Runs before authorization.
/// </summary>
public sealed class AgentEndpointRestriction : IMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        // 沒有對到端點的路徑交給後面回 404。
        if (!context.User.IsAgent()
            || context.GetEndpoint() is not { } endpoint
            || endpoint.Metadata.GetMetadata<AllowsAgentsMetadata>() is not null)
        {
            await next(context);
            return;
        }

        await ApiProblem.FromFailure(FailureProvider.CreateFailure(ApiProblem.AgentNotAllowedCode), context)
            .ExecuteAsync(context);
    }
}
