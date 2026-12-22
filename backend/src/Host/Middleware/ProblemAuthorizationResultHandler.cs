using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// Overrides the ASP.NET Core default authorization failure responses so that both a missing /
/// invalid token (401) and a failed role policy (403) carry an RFC 9457 Problem Details body
/// (api-spec.md §2.2), consistent with every other Failure response in this API.
/// </summary>
public class ProblemAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private static readonly AuthorizationMiddlewareResultHandler DefaultHandler = new();

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Challenged)
        {
            // 讓 JwtBearer 照常寫 WWW-Authenticate header，body 再由本處補上。
            await context.ChallengeAsync();
            await WriteProblemAsync(context, ApiProblem.UnauthorizedCode);
            return;
        }

        if (authorizeResult.Forbidden)
        {
            await WriteProblemAsync(context, ApiProblem.ForbiddenCode);
            return;
        }

        await DefaultHandler.HandleAsync(next, context, policy, authorizeResult);
    }

    private static Task WriteProblemAsync(HttpContext context, string code)
        => ApiProblem.FromFailure(FailureProvider.CreateFailure(code), context).ExecuteAsync(context);
}
