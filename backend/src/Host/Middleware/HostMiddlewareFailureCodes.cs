using ApiKeyManagement.SharedWeb;

namespace ApiKeyManagement.Api.Middleware;

public static class HostMiddlewareFailureCodes
{
    public const string InternalError = ApiProblem.InternalErrorCode;

    public const string Conflict = "CONFLICT";

    public const string ValidationError = "VALIDATION_ERROR";

    public const string ServiceUnavailable = ApiProblem.ServiceUnavailableCode;

    public const string RateLimited = ApiProblem.RateLimitedCode;

    public const string TokenRevoked = ApiProblem.TokenRevokedCode;
}
