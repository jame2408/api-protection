using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.SharedWeb;

/// <summary>
/// Maps a <see cref="Failure"/> to an RFC 9457 Problem Details response (api-spec.md §2.2 錯誤).
/// Single source for the error wire envelope so endpoints don't hand-roll bodies (ADR-031).
/// Mapping a failure code to an HTTP status is an HTTP-boundary decision: each BC registers its
/// own codes as a <see cref="FailureStatusMap"/>, never in the Service/Handler.
/// </summary>
public static class ApiProblem
{
    private const string TypeBaseUri = "https://api.example.com/errors/";

    private const string ValidationErrorPrefix = "VALIDATION_ERROR";

    // Generic authorization-denial code (api-spec.md §2.2 FORBIDDEN row). Not a per-BC
    // *FailureCodes constant because the authorization policy runs in Program.cs / the
    // authorization middleware — before any BC Handler executes — so no BC "owns" this code.
    public const string ForbiddenCode = "FORBIDDEN";

    // 同上：認證失敗發生在任何 BC Handler 之前。
    public const string UnauthorizedCode = "UNAUTHORIZED";

    // AI 代理人呼叫沒有開放給它的操作（ADR-062 §2）。
    public const string AgentNotAllowedCode = "AGENT_NOT_ALLOWED";

    private const string AgentRefusalPrefix = "AGENT_";

    public const string PayloadTooLargeCode = "PAYLOAD_TOO_LARGE";

    public const string ServiceUnavailableCode = "SERVICE_UNAVAILABLE";

    public const string RateLimitedCode = "RATE_LIMITED";

    public const string TokenRevokedCode = "TOKEN_REVOKED";

    public const string InternalErrorCode = "INTERNAL_ERROR";

    /// <summary>Builds the RFC 9457 response for a failure. <c>errorCode</c> carries the stable
    /// <see cref="Failure.Code"/>; <c>traceId</c> ties the response to server logs.</summary>
    /// <param name="details">Extra members the caller needs to act on the failure (ADR-004 §4 keeps
    /// them off <see cref="Failure"/>).</param>
    public static IResult FromFailure(
        Failure failure, HttpContext http, IReadOnlyDictionary<string, object?>? details = null)
    {
        var code = failure.Code;
        var (status, title) = Resolve(code, http.RequestServices.GetRequiredService<FailureStatusRegistry>());

        // RFC 6750 §3.1。角色、租戶與擁有者的拒絕都用這個碼，在這裡加才不會漏掉任何一處。
        if (code == ForbiddenCode)
            http.Response.Headers.WWWAuthenticate = "Bearer error=\"insufficient_scope\"";

        // 對 AI 的拒絕都記安全事件（ADR-062 Implementation Rule 5），不論由中介層或 Handler 判定。
        if (code.StartsWith(AgentRefusalPrefix, StringComparison.Ordinal))
            RecordAgentRefusal(code, http);

        var extensions = new Dictionary<string, object?>(details ?? new Dictionary<string, object?>())
        {
            ["errorCode"] = code,
            ["traceId"] = http.TraceIdentifier,
        };

        return Results.Problem(
            type: TypeBaseUri + ToKebab(code),
            title: title,
            statusCode: status,
            extensions: extensions);
    }

    private static void RecordAgentRefusal(string code, HttpContext http)
        => http.RequestServices.GetService<ISecurityEventRecorder>()?.Record(
            HttpSecurityEvents.From(http, SecurityEventTypes.RoleDenied, code.ToLowerInvariant()) with
            {
                TargetTenantId = http.Request.RouteValues["tenantId"] as string,
            });

    private static FailureStatus Resolve(string code, FailureStatusRegistry registry)
    {
        // Unknown code: still a well-formed RFC 9457 body, surfaced as a 500 with the code preserved.
        return StatusOf(code, registry) ?? new(StatusCodes.Status500InternalServerError, "Internal Error");
    }

    /// <returns>Null for a code nobody registered; the API documents refuse to publish one.</returns>
    public static FailureStatus? StatusOf(string code, FailureStatusRegistry registry)
    {
        if (registry.Find(code) is { } mapped)
        {
            return mapped;
        }

        // VALIDATION_ERROR and VALIDATION_ERROR:{detail}; not every code that happens to share the letters.
        if (code == ValidationErrorPrefix
            || code.StartsWith(ValidationErrorPrefix + ":", StringComparison.Ordinal))
        {
            return new(StatusCodes.Status400BadRequest, "Validation Error");
        }

        return null;
    }

    // KEY_LIMIT_EXCEEDED -> key-limit-exceeded; VALIDATION_ERROR:scopes_empty -> validation-error-scopes-empty
    private static string ToKebab(string code)
        => code.ToLowerInvariant().Replace('_', '-').Replace(':', '-');
}
