using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using ApiKeyManagement.Infrastructure;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Authentication;

namespace ApiKeyManagement.Api.Middleware;

/// <summary>
/// Per-minute allowances of the management API (api-spec.md §2.8): one per signed-in caller, a smaller
/// one for their costly operations, a separate one per token for signing out, and one per source address
/// for requests without a usable token. An AI agent acting for a user has its own two (ADR-062 §5), and
/// nothing it does is taken from the user's.
/// Runs between authentication and authorization, so that <c>sub</c> is only ever a verified one and a
/// refused request reaches nothing further. Each replica counts for itself.
/// </summary>
/// <remarks>
/// Buckets are kept per caller and reclaimed by the partitioned limiter once they have been full for
/// ten seconds, which takes at most about a minute after the last request: what is held is bounded by
/// the callers of the last minute or so, however many there have ever been.
/// </remarks>
public sealed class ManagementRateLimiting : IMiddleware, IDisposable
{
    public const string MeterName = "ApiKeyManagement.ManagementRateLimit";

    private static readonly string[] Reasons = ["user", "heavy", "anonymous", "agent", "agent_heavy"];

    private readonly ManagementRateLimitSettings _settings;
    private readonly ISecurityEventRecorder _events;
    private readonly RefusedTokens _refusedTokens;
    private readonly (int Requests, int HeavyOperations) _agentLimits;
    private readonly PartitionedRateLimiter<Bucket> _limiter =
        PartitionedRateLimiter.Create<Bucket, Bucket>(
            bucket => RateLimitPartition.GetTokenBucketLimiter(bucket, Options));

    private readonly long[] _refused = new long[Reasons.Length];

    public ManagementRateLimiting(
        ManagementRateLimitSettings settings, ISecurityEventRecorder events, RefusedTokens refusedTokens,
        IMeterFactory meterFactory, IConfiguration configuration)
    {
        _agentLimits = RequiredConfiguration.AgentRateLimits(configuration);
        _settings = settings;
        _events = events;
        _refusedTokens = refusedTokens;
        // 沒有啟用 AI 代理人時不多出它的兩個類別，指標與以前相同。
        var reported = RequiredConfiguration.AgentClients(configuration).Count > 0 ? Reasons.Length : (int)Kind.Agent;
        meterFactory.Create(MeterName).CreateObservableCounter(
            "apikeymgmt.management.rate_limited",
            () => Reasons.Take(reported).Select((reason, kind) => new Measurement<long>(
                Interlocked.Read(ref _refused[kind]), new KeyValuePair<string, object?>("kind", reason))));
    }

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var listed = context.GetEndpoint()?.Metadata.GetMetadata<RateLimitMetadata>()?.Class;
        if (listed == RateLimitClass.Exempt)
        {
            await next(context);
            return;
        }

        var limits = await _settings.CurrentAsync(context.RequestServices);
        // 只有兩種情況要看權杖本身：登出以權杖計；這個副本拒絕過的權杖不再算本人的。
        var token = listed == RateLimitClass.SignOut || !_refusedTokens.IsEmpty
            ? await context.GetTokenAsync("access_token")
            : null;
        var refusedAs = token is null ? null : _refusedTokens.Find(token);
        var (heavy, signingOut) =
            (listed == RateLimitClass.Heavy, listed == RateLimitClass.SignOut ? token : null);
        if (Refusal(context, limits, heavy, signingOut, refusedAs is not null) is not { } refusal)
        {
            await next(context);
            return;
        }

        await RefuseAsync(context, refusal.Kind, refusal.Wait, refusedAs);
    }

    public void Dispose() => _limiter.Dispose();

    /// <param name="signingOut">The token being signed out, if that is what the request does.</param>
    /// <param name="signedOut">The token is one this replica has already refused.</param>
    /// <returns>Null when admitted.</returns>
    private (Kind Kind, TimeSpan Wait)? Refusal(
        HttpContext context, PlatformSettingsSnapshot limits, bool heavy, string? signingOut, bool signedOut)
    {
        var subject = !signedOut && context.User.Identity?.IsAuthenticated == true
            ? context.User.FindFirst("sub")?.Value
            : null;
        if (subject is null)
        {
            return Take(
                Kind.Anonymous, Source(context.Connection.RemoteIpAddress), limits.AnonymousRequestsPerMinute);
        }

        // 以「本人＋AI」計：AI 用完自己的額度，本人照常操作。
        if (context.User.FindFirst(Actor.AgentClaim)?.Value is { } agent)
        {
            return (heavy ? Take(Kind.AgentHeavy, subject, _agentLimits.HeavyOperations, agent: agent) : null)
                   ?? Take(Kind.Agent, subject, _agentLimits.Requests, agent: agent);
        }

        // 不含簽章段：它可以有不只一種寫法，每種寫法不該各拿一份額度。
        if (signingOut is not null)
        {
            return Take(
                Kind.User, signingOut[..signingOut.LastIndexOf('.')], limits.ManagementRequestsPerMinute,
                signOut: true);
        }

        // 重操作先查：被這一項擋下的請求不佔一般額度，查詢仍可使用。
        return (heavy ? Take(Kind.Heavy, subject, limits.HeavyOperationsPerMinute) : null)
               ?? Take(Kind.User, subject, limits.ManagementRequestsPerMinute);
    }

    private (Kind Kind, TimeSpan Wait)? Take(
        Kind kind, string caller, int perMinute, bool signOut = false, string? agent = null)
    {
        using var lease = _limiter.AttemptAcquire(new Bucket(kind, caller, perMinute, signOut, agent));
        if (lease.IsAcquired)
            return null;

        return (kind, lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? wait : TimeSpan.Zero);
    }

    // 不寫一般日誌：被灌爆時每個請求一筆只會雪上加霜；安全事件會合併計數。
    private async Task RefuseAsync(HttpContext context, Kind kind, TimeSpan wait, string? refusedAs)
    {
        Interlocked.Increment(ref _refused[(int)kind]);
        var refused = HttpSecurityEvents.From(context, SecurityEventTypes.RateLimited, Reasons[(int)kind]);
        // 與計數用同一個來源：逐一記下 /64 內的位址，一個人就能用掉整個類型的事件額度。
        _events.Record(kind == Kind.Anonymous
            ? refused with { SourceIp = Source(context.Connection.RemoteIpAddress) }
            : refused);
        // 有效的權杖不受來源額度影響，所以 429 仍分辨得出真假。不記下來，先把額度打空的人就能一直試而不觸發
        // 「偽造登入權杖」告警。
        if (kind == Kind.Anonymous && context.Request.Headers.Authorization.Count > 0)
        {
            // 已作廢的權杖照原因記：它的簽章是對的，不是偽造；「使用已登出的權杖」告警仍要算到。
            _events.Record(HttpSecurityEvents.From(
                context, SecurityEventTypes.TokenRejected,
                refusedAs ?? await ProblemAuthorizationResultHandler.RejectionReasonAsync(context)));
        }

        context.Response.Headers.RetryAfter =
            Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

        await ApiProblem.FromFailure(
                FailureProvider.CreateFailure(HostMiddlewareFailureCodes.RateLimited), context)
            .ExecuteAsync(context);
    }

    // 上限是 key 的一部分：設定改變後用新的桶，舊的閒置後回收。
    private static TokenBucketRateLimiterOptions Options(Bucket bucket) => new()
    {
        TokenLimit = bucket.PerMinute,
        TokensPerPeriod = 1,
        ReplenishmentPeriod = TimeSpan.FromMinutes(1) / bucket.PerMinute,
        QueueLimit = 0,
    };

    // 一個 IPv6 用戶通常拿到整個 /64，逐一位址計數等於沒有限制。
    private static string Source(IPAddress? address)
    {
        if (address is null)
            return string.Empty;

        if (address.AddressFamily == AddressFamily.InterNetworkV6 && !address.IsIPv4MappedToIPv6)
        {
            var bytes = address.GetAddressBytes();
            bytes.AsSpan(8).Clear();
            address = new IPAddress(bytes);
        }

        return SourceAddresses.Canonical(address);
    }

    // 順序同 Reasons。
    private enum Kind
    {
        User,
        Heavy,
        Anonymous,
        Agent,
        AgentHeavy,
    }

    private readonly record struct Bucket(Kind Kind, string Caller, int PerMinute, bool SignOut, string? Agent);
}
