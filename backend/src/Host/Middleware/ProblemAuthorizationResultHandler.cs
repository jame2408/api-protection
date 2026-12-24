using ApiKeyManagement.Audit.CreateConsoleSession;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.IdentityModel.Tokens;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// Overrides the ASP.NET Core default authorization failure responses so that both a missing /
/// invalid token (401) and a failed role policy (403) carry an RFC 9457 Problem Details body
/// (api-spec.md §2.2), consistent with every other Failure response in this API.
/// </summary>
public class ProblemAuthorizationResultHandler(ISecurityEventRecorder events)
    : IAuthorizationMiddlewareResultHandler
{
    private static readonly string[] LoginFailures = ["state", "expired", "idp", "role", "size"];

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
            events.Record(HttpSecurityEvents.From(
                context, SecurityEventTypes.TokenRejected, await RejectionReasonAsync(context)));
            await WriteProblemAsync(context, ApiProblem.UnauthorizedCode);
            return;
        }

        if (authorizeResult.Forbidden)
        {
            events.Record(HttpSecurityEvents.From(context, SecurityEventTypes.RoleDenied) with
            {
                TargetTenantId = context.Request.RouteValues["tenantId"] as string,
            });
            await WriteProblemAsync(context, ApiProblem.ForbiddenCode);
            return;
        }

        await DefaultHandler.HandleAsync(next, context, policy, authorizeResult);
    }

    // 只回報分類：例外訊息可能帶 token 內容。
    private static async Task<string> RejectionReasonAsync(HttpContext context)
    {
        if (context.Request.Headers.Authorization.Count == 0)
        {
            var failure = context.Request.Headers[CreateConsoleSessionEndpoint.FailureHeader].ToString();
            var atLogin = context.GetEndpoint() is RouteEndpoint
            {
                RoutePattern.RawText: CreateConsoleSessionEndpoint.Route
            };

            return atLogin && LoginFailures.Contains(failure, StringComparer.Ordinal) ? "login_" + failure : "missing";
        }

        // 驗證結果在同一個請求內有快取，這裡不會再驗一次。
        var exception = (await context.AuthenticateAsync()).Failure;
        if (exception is AggregateException aggregate)
            exception = aggregate.InnerExceptions[0];

        return exception switch
        {
            SecurityTokenExpiredException => "expired",
            SecurityTokenInvalidSignatureException => "invalid_signature",
            SecurityTokenInvalidIssuerException or SecurityTokenInvalidAudienceException
                or SecurityTokenNoExpirationException or SecurityTokenNotYetValidException
                or SecurityTokenInvalidLifetimeException or AuthenticationFailureException => "invalid_claims",
            _ => "invalid",
        };
    }

    private static Task WriteProblemAsync(HttpContext context, string code)
        => ApiProblem.FromFailure(FailureProvider.CreateFailure(code), context).ExecuteAsync(context);
}
