using ApiKeyManagement.KeyLifecycle.Domain.Exceptions;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// The HTTP boundary of unexpected exceptions, as RFC 9457 (api-spec.md §2.2). Write conflicts are
/// the caller's to retry, so they surface as 409 instead of 500 (ADR-033 §3).
/// </summary>
public partial class UnhandledExceptionMiddleware(
    RequestDelegate next,
    ILogger<UnhandledExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            var code = CodeOf(ex);
            if (code == HostMiddlewareFailureCodes.InternalError)
            {
                logger.LogError(
                    ex,
                    "Unhandled exception while processing {Method} {Path}",
                    context.Request.Method,
                    context.Request.Path);
            }
            else
            {
                LogRejected(logger, ex, context.Request.Method, context.Request.Path.Value, code);
            }

            await ApiProblem.FromFailure(FailureProvider.CreateFailure(code), context).ExecuteAsync(context);
        }
    }

    [LoggerMessage(LogLevel.Information, "{Method} {Path} rejected with {Code}")]
    private static partial void LogRejected(
        ILogger logger, Exception exception, string method, string? path, string code);

    private static string CodeOf(Exception exception) => exception switch
    {
        BadHttpRequestException => HostMiddlewareFailureCodes.ValidationError,
        DbUpdateConcurrencyException or KeyWriteConflictException => HostMiddlewareFailureCodes.Conflict,
        DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }
            => HostMiddlewareFailureCodes.Conflict,
        _ => HostMiddlewareFailureCodes.InternalError,
    };
}
