using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Security.Claims;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.Security;

/// <summary>
/// Decides whether a token with the former <c>System</c> role is still accepted, and keeps the
/// callers that depend on it visible until the role can be switched off.
/// </summary>
public sealed partial class LegacySystemRole
{
    public const string MeterName = "ApiKeyManagement.Authentication";

    // sub 來自權杖，數量沒有上限；名單要有。
    private const int MaxNamedCallers = 100;

    private readonly bool _accepted;
    private readonly ILogger<LegacySystemRole> _logger;
    private readonly ConcurrentDictionary<string, bool> _named = new(StringComparer.Ordinal);
    private int _namedCount;
    private long _calls;

    public LegacySystemRole(
        IConfiguration configuration, IMeterFactory meterFactory, ILogger<LegacySystemRole> logger)
    {
        _accepted = RequiredConfiguration.AcceptsLegacySystemRole(configuration);
        _logger = logger;
        meterFactory.Create(MeterName).CreateObservableCounter(
            "apikeymgmt.auth.legacy_system_role", () => Interlocked.Read(ref _calls));
    }

    /// <summary>False when the verified token carries the legacy role and it is switched off.</summary>
    public bool Admits(ClaimsPrincipal principal)
    {
        if (!principal.IsInRole(MachineRoles.LegacySystem))
            return true;
        if (!_accepted)
            return false;

        Interlocked.Increment(ref _calls);
        var subject = principal.FindFirst("sub")!.Value;
        // 熱路徑：見過的呼叫端只做一次無鎖查找，不配置記憶體。
        if (Volatile.Read(ref _namedCount) < MaxNamedCallers
            && !_named.ContainsKey(subject)
            && _named.TryAdd(subject, true)
            && Interlocked.Increment(ref _namedCount) <= MaxNamedCallers)
        {
            LogCaller(_logger, subject);
        }

        return true;
    }

    [LoggerMessage(LogLevel.Warning,
        "A token with the legacy System role was accepted (sub {Subject}); move this caller to its own machine role")]
    private static partial void LogCaller(ILogger logger, string subject);
}
