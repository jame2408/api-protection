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
            RecordForbidden(context);
            await WriteProblemAsync(context, ApiProblem.ForbiddenCode);
            return;
        }

        await DefaultHandler.HandleAsync(next, context, policy, authorizeResult);
    }

    // 角色先擋下的請求走不到 TenantScopeFilter；衝著別的租戶來的仍是跨租戶嘗試。
    private void RecordForbidden(HttpContext context)
    {
        var target = context.Request.RouteValues["tenantId"] as string;
        var own = context.User.FindFirst("tenantId")?.Value;
        var crossTenant = target is not null && !string.IsNullOrEmpty(own)
                                             && !string.Equals(own, target, StringComparison.Ordinal);
        var securityEvent = crossTenant
            ? HttpSecurityEvents.From(context, SecurityEventTypes.CrossTenantDenied, "tenant")
            : HttpSecurityEvents.From(context, SecurityEventTypes.RoleDenied);

        events.Record(securityEvent with { TargetTenantId = target });
    }

    /// <summary>Why the request has no usable token; a category only, as exception messages may quote it.</summary>
    internal static async Task<string> RejectionReasonAsync(HttpContext context)
    {
        if (context.Request.Headers.Authorization.Count == 0)
        {
            var atLogin = context.GetEndpoint() is RouteEndpoint
            {
                RoutePattern.RawText: CreateConsoleSessionEndpoint.Route
            };

            return (atLogin ? CreateConsoleSessionEndpoint.FailureReason(context) : null) ?? "missing";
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
