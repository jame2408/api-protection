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

    /// <summary>
    /// Why the console refused a sign-in: it may have no token to send, or be stricter about one than this API.
    /// </summary>
    public const string FailureHeader = "X-Console-Login-Failure";

    private static readonly string[] Failures = ["state", "expired", "idp", "role", "size", "rejected"];

    /// <returns>The reason to record, or null when the console reported no known failure.</returns>
    public static string? FailureReason(HttpContext http)
    {
        var failure = http.Request.Headers[FailureHeader].ToString();

        return Failures.Contains(failure, StringComparer.Ordinal) ? "login_" + failure : null;
    }

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            Route,
            (ISecurityEventRecorder events, HttpContext httpContext) =>
            {
                var refused = FailureReason(httpContext);
                events.Record(HttpSecurityEvents.From(
                    httpContext,
                    refused is null ? SecurityEventTypes.ConsoleLoginSucceeded : SecurityEventTypes.TokenRejected,
                    refused));

                return Results.NoContent();
            })
            .RequireAuthorization(policy => policy.RequireRole(
                "PlatformAdmin", "SecurityAdmin", "TenantAdmin", "Consumer"));
    }
}
