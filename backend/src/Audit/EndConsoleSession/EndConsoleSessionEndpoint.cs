using ApiKeyManagement.Audit.CreateConsoleSession;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Audit.EndConsoleSession;

/// <summary>
/// Signing out: the token the request carries is refused from now on, so that a copy of it is of no
/// further use (api-spec.md §3.8.3).
/// </summary>
public static class EndConsoleSessionEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapDelete(
            CreateConsoleSessionEndpoint.Route,
            async (IRevokedTokens revoked, ISecurityEventRecorder events, HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var session = (await httpContext.AuthenticateAsync()).Properties!;
                await revoked.RevokeAsync(
                    session.GetTokenValue("access_token")!, session.ExpiresUtc ?? DateTimeOffset.MaxValue, cancel);
                events.Record(HttpSecurityEvents.From(httpContext, SecurityEventTypes.ConsoleLogout));

                return Results.NoContent();
            })
            .RequireAuthorization(policy => policy.RequireRole(AuditRoles.ConsoleUsers));
    }
}
