using System.Collections.Concurrent;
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
/// the caller's to retry, so they surface as 409 instead of 500 (ADR-033 §3). A passing database failure
/// is a 503; each kind of it is logged once per <see cref="OutageLogInterval"/>, not once per request.
/// </summary>
public partial class UnhandledExceptionMiddleware(
    RequestDelegate next,
    TimeProvider clock,
    ILogger<UnhandledExceptionMiddleware> logger)
{
    public static readonly TimeSpan OutageLogInterval = TimeSpan.FromSeconds(10);

    private const string RetryAfterSeconds = "1";

    private readonly ConcurrentDictionary<string, OutageLog> _outages = new(StringComparer.Ordinal);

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
                RecordOutage(ex, context.Request);
            }
            else
            {
                LogRejected(logger, ex, context.Request.Method, context.Request.Path.Value, code);
            }

            await ApiProblem.FromFailure(FailureProvider.CreateFailure(code), context).ExecuteAsync(context);
        }
    }

    // 依類型分開節流：停機期間的連線失敗不能蓋掉同時發生的死結或逾時。
    private void RecordOutage(Exception exception, HttpRequest request)
    {
        var kind = DatabaseFailureOf(exception)!;
        if (_outages.GetOrAdd(kind, _ => new OutageLog()).TryTake(clock.GetUtcNow().UtcTicks, out var unlogged))
            LogOutage(logger, exception, kind, request.Method, request.Path.Value, unlogged);
    }

    /// <summary>
    /// The SQLSTATE, or the network-level cause, of a failure that may pass; null for any other. EF Core
    /// wraps the driver's exception, so the whole chain counts.
    /// </summary>
    private static string? DatabaseFailureOf(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            switch (exception)
            {
                // 57P01–57P03：伺服器關閉或尚未就緒。
                case PostgresException postgres
                    when postgres.IsTransient || postgres.SqlState.StartsWith("57P0", StringComparison.Ordinal):
                    return postgres.SqlState;
                case NpgsqlException { IsTransient: true }:
                    return exception.InnerException?.GetType().Name ?? nameof(NpgsqlException);
            }
        }

        return null;
    }

    private sealed class OutageLog
    {
        private long _dueAt;
        private long _unlogged;

        public bool TryTake(long now, out long unlogged)
        {
            var due = Interlocked.Read(ref _dueAt);
            var isMine = now >= due
                && Interlocked.CompareExchange(ref _dueAt, now + OutageLogInterval.Ticks, due) == due;
            unlogged = isMine ? Interlocked.Exchange(ref _unlogged, 0) : Interlocked.Increment(ref _unlogged);

            return isMine;
        }
    }

    // BadHttpRequestException 也是 IOException，但對方還在線上時要回 400。
    private static bool IsClientAbort(Exception exception, HttpContext context)
        => exception is ConnectionResetException
            || (context.RequestAborted.IsCancellationRequested
                && exception is OperationCanceledException or IOException);

    [LoggerMessage(
        LogLevel.Error,
        "Database failure {Kind} on {Method} {Path}; {Unlogged} more requests failed this way since the last such entry")]
    private static partial void LogOutage(
        ILogger logger, Exception exception, string kind, string method, string? path, long unlogged);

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
        _ when DatabaseFailureOf(exception) is not null => HostMiddlewareFailureCodes.ServiceUnavailable,
        _ => HostMiddlewareFailureCodes.InternalError,
    };
}
