using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Audit.CreateConsoleSession;

/// <summary>
/// The management console calls this with the user's token at sign-in, so that a sign-in leaves a
/// trace; a refused token is recorded by the ordinary 401 path under this route.
/// </summary>
public static class CreateConsoleSessionEndpoint
{
    public const string Route = "/api/v1/console/sessions";

    /// <summary>Why a sign-in that had no token to send failed.</summary>
    public const string FailureHeader = "X-Console-Login-Failure";

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            Route,
            (ISecurityEventRecorder events, HttpContext httpContext) =>
            {
                events.Record(HttpSecurityEvents.From(httpContext, SecurityEventTypes.ConsoleLoginSucceeded));

                return Results.NoContent();
            })
            .RequireAuthorization(policy => policy.RequireRole(
                "PlatformAdmin", "SecurityAdmin", "TenantAdmin", "Consumer"));
    }
}
