using ApiKeyManagement.Api.Middleware;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Api.Auth;

/// <summary>
/// Fetches the IdP's signing keys at startup, retrying with backoff, so that readiness and requests
/// know whether any token can be verified yet (ADR-036). Once fetched it stays so: the middleware
/// keeps the last keys when the IdP goes away.
/// </summary>
public sealed partial class OidcSigningKeys(
    IOptionsMonitor<JwtBearerOptions> options, ILogger<OidcSigningKeys> logger) : BackgroundService
{
    private static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(15);

    private readonly TaskCompletionSource _firstAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _loaded;

    public bool Loaded => _loaded;

    /// <summary>Completes once it is known whether the first fetch worked.</summary>
    public Task FirstAttempt => _firstAttempt.Task;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var configuration = options.Get(JwtBearerDefaults.AuthenticationScheme).ConfigurationManager!;
        for (var delay = FirstDelay; !stoppingToken.IsCancellationRequested; delay = Next(delay))
        {
            try
            {
                var fetched = await configuration.GetConfigurationAsync(stoppingToken);
                if (fetched.SigningKeys.Count > 0)
                {
                    _loaded = true;
                    _firstAttempt.TrySetResult();
                    return;
                }

                LogNoKeys(logger);
                configuration.RequestRefresh();
            }
            // 任何抓取失敗都只是「還沒有金鑰」；停機時的取消除外。
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogFetchFailed(logger, ex);
            }

            _firstAttempt.TrySetResult();
            await Task.Delay(delay, stoppingToken);
        }
    }

    private static TimeSpan Next(TimeSpan delay)
        => delay * 2 < MaxDelay ? delay * 2 : MaxDelay;

    [LoggerMessage(LogLevel.Warning, "The signing keys could not be fetched from the identity provider; retrying")]
    private static partial void LogFetchFailed(ILogger logger, Exception exception);

    [LoggerMessage(LogLevel.Warning, "The identity provider published no signing key; retrying")]
    private static partial void LogNoKeys(ILogger logger);
}

/// <summary>Readiness in OIDC mode: without a key every authenticated request would fail.</summary>
internal sealed class OidcSigningKeysHealthCheck(OidcSigningKeys keys) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancel = default)
        // Degraded 而非 Unhealthy：後者每次探測都記一筆 Error。readiness 把兩者都回 503。
        => Task.FromResult(keys.Loaded ? HealthCheckResult.Healthy() : HealthCheckResult.Degraded());
}

/// <summary>
/// Answers 503 to a bearer token while there is no key to check it with: it is this service that
/// cannot decide, not the token that is wrong. Nothing is logged per request.
/// </summary>
public sealed class OidcSigningKeysGate(RequestDelegate next, OidcSigningKeys keys)
{
    private static readonly TimeSpan FirstAttemptWait = TimeSpan.FromSeconds(5);
    private const string RetryAfterSeconds = "5";

    public async Task InvokeAsync(HttpContext context)
    {
        if (!keys.Loaded && HasBearerToken(context.Request))
        {
            // 剛啟動時第一次抓取還沒回來；等它，而不是立刻拒絕。
            await Task.WhenAny(keys.FirstAttempt, Task.Delay(FirstAttemptWait, context.RequestAborted));
            if (!keys.Loaded)
            {
                context.Response.Headers.RetryAfter = RetryAfterSeconds;
                await ApiProblem.FromFailure(
                        FailureProvider.CreateFailure(HostMiddlewareFailureCodes.ServiceUnavailable), context)
                    .ExecuteAsync(context);
                return;
            }
        }

        await next(context);
    }

    private static bool HasBearerToken(HttpRequest request)
        => request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
}
