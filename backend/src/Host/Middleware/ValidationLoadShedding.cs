using System.Diagnostics.Metrics;
using System.Threading.RateLimiting;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>Configuration section "ValidationLoad".</summary>
public sealed class ValidationLoadOptions
{
    public const string SectionName = "ValidationLoad";

    /// <summary>Validations one instance works on at a time; further ones are refused at once.</summary>
    public int MaxConcurrentRequests { get; set; } = 512;
}

/// <summary>
/// Refuses validations beyond the concurrency limit with 503 before any work is spent on them: past
/// capacity, queueing would only make every caller time out. Runs before authentication, which is
/// itself part of that work.
/// </summary>
public sealed class ValidationLoadShedding : IMiddleware, IDisposable
{
    public const string MeterName = "ApiKeyManagement.Validation";

    private const string RetryAfterSeconds = "1";

    private readonly ConcurrencyLimiter _limiter;
    private long _shed;

    public ValidationLoadShedding(IOptions<ValidationLoadOptions> options, IMeterFactory meterFactory)
    {
        _limiter = new ConcurrencyLimiter(new ConcurrencyLimiterOptions
        {
            PermitLimit = options.Value.MaxConcurrentRequests,
            QueueLimit = 0,
        });
        // 觀察式：從啟動就有 0 值，告警規則才不會漏掉第一次。
        meterFactory.Create(MeterName).CreateObservableCounter(
            "apikeymgmt.validation.shed", () => Interlocked.Read(ref _shed));
    }

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        // 比對路由結果而非路徑字串：結尾多一個斜線也會對到同一個端點。
        if (context.GetEndpoint() is not RouteEndpoint { RoutePattern.RawText: ValidateKeyEndpoint.Route })
        {
            await next(context);
            return;
        }

        using var lease = _limiter.AttemptAcquire();
        if (lease.IsAcquired)
        {
            await next(context);
            return;
        }

        // 每個請求記一筆日誌會在超載時雪上加霜，只留計數。
        Interlocked.Increment(ref _shed);
        context.Response.Headers.RetryAfter = RetryAfterSeconds;
        await ApiProblem.FromFailure(
                FailureProvider.CreateFailure(HostMiddlewareFailureCodes.ServiceUnavailable), context)
            .ExecuteAsync(context);
    }

    public void Dispose() => _limiter.Dispose();
}
