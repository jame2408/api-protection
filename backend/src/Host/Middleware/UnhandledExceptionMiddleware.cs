using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Domain.Exceptions;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Connections;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// The HTTP boundary of unexpected exceptions, as RFC 9457 (api-spec.md §2.2). Write conflicts are
/// the caller's to retry, so they surface as 409 instead of 500 (ADR-033 §3). An unreachable database
/// is a 503 and is logged once per <see cref="OutageLogInterval"/>, not once per request.
/// </summary>
public partial class UnhandledExceptionMiddleware(
    RequestDelegate next,
    TimeProvider clock,
    ILogger<UnhandledExceptionMiddleware> logger)
{
    public static readonly TimeSpan OutageLogInterval = TimeSpan.FromSeconds(10);

    private const string RetryAfterSeconds = "1";

    private long _nextOutageLogAt;
    private long _unloggedOutageFailures;

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (IsClientAbort(ex, context))
        {
            // 對方已經離線，沒有人收得到回應，也不是服務端的錯。
            LogAborted(logger, context.Request.Method, context.Request.Path.Value);
            if (!context.Response.HasStarted)
                context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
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
            else if (code == HostMiddlewareFailureCodes.ServiceUnavailable)
            {
                context.Response.Headers.RetryAfter = RetryAfterSeconds;
                RecordOutage(ex);
            }
            else
            {
                LogRejected(logger, ex, context.Request.Method, context.Request.Path.Value, code);
            }

            await ApiProblem.FromFailure(FailureProvider.CreateFailure(code), context).ExecuteAsync(context);
        }
    }

    private void RecordOutage(Exception exception)
    {
        var now = clock.GetUtcNow().UtcTicks;
        var due = Interlocked.Read(ref _nextOutageLogAt);
        if (now < due
            || Interlocked.CompareExchange(ref _nextOutageLogAt, now + OutageLogInterval.Ticks, due) != due)
        {
            Interlocked.Increment(ref _unloggedOutageFailures);
            return;
        }

        LogOutage(logger, exception, Interlocked.Exchange(ref _unloggedOutageFailures, 0));
    }

    /// <summary>EF Core wraps the driver's exception, so the whole chain counts.</summary>
    private static bool IsDatabaseUnavailable(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            if (exception is NpgsqlException { IsTransient: true })
                return true;
        }

        return false;
    }

    // BadHttpRequestException 也是 IOException，但對方還在線上時要回 400。
    private static bool IsClientAbort(Exception exception, HttpContext context)
        => exception is ConnectionResetException
            || (context.RequestAborted.IsCancellationRequested
                && exception is OperationCanceledException or IOException);

    [LoggerMessage(LogLevel.Error, "The database is unavailable; {Unlogged} more requests failed since the last such entry")]
    private static partial void LogOutage(ILogger logger, Exception exception, long unlogged);

    [LoggerMessage(LogLevel.Debug, "{Method} {Path} aborted by the client")]
    private static partial void LogAborted(ILogger logger, string method, string? path);

    [LoggerMessage(LogLevel.Information, "{Method} {Path} rejected with {Code}")]
    private static partial void LogRejected(
        ILogger logger, Exception exception, string method, string? path, string code);

    private static string CodeOf(Exception exception) => exception switch
    {
        BadHttpRequestException => HostMiddlewareFailureCodes.ValidationError,
        DbUpdateConcurrencyException or KeyWriteConflictException => HostMiddlewareFailureCodes.Conflict,
        // 兩個請求同時登記同一把公鑰時，輸的一方要拿到和事先檢查相同的碼。
        DbUpdateException
        {
            InnerException: PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_ApiKeys_TenantId_PublicKeyThumbprint"
            }
        } => ApiKeyFailureCodes.PublicKeyAlreadyRegistered,
        DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }
            => HostMiddlewareFailureCodes.Conflict,
        _ when IsDatabaseUnavailable(exception) => HostMiddlewareFailureCodes.ServiceUnavailable,
        _ => HostMiddlewareFailureCodes.InternalError,
    };
}
