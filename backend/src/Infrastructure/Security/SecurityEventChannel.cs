using System.Diagnostics.Metrics;
using System.Threading.Channels;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.Infrastructure.Security;

/// <summary>An event as it waits to be written.</summary>
public sealed record QueuedSecurityEvent(SecurityEvent Event, DateTimeOffset At);

/// <summary>Bounded in-process buffer between the request path and <see cref="SecurityEventWriter"/>.</summary>
public sealed class SecurityEventChannel : ISecurityEventRecorder
{
    public const string MeterName = "ApiKeyManagement.SecurityEvents";

    // 佇列的底層陣列以倍數成長：8192 個參考仍小於大型物件堆積的門檻。
    public const int Capacity = 8192;

    private readonly Channel<QueuedSecurityEvent> _channel = Channel.CreateBounded<QueuedSecurityEvent>(Capacity);
    private readonly TimeProvider _clock;
    private long _dropped;

    public SecurityEventChannel(TimeProvider clock, IMeterFactory meterFactory)
    {
        _clock = clock;
        // 觀察式計數器從啟動就有 0 值；一般計數器在第一次發生前不存在，告警規則會漏掉第一次。
        meterFactory.Create(MeterName).CreateObservableCounter(
            "apikeymgmt.security_events.dropped", () => Interlocked.Read(ref _dropped));
    }

    public ChannelReader<QueuedSecurityEvent> Reader => _channel.Reader;

    public void CountDropped(long events) => Interlocked.Add(ref _dropped, events);

    public void Record(SecurityEvent securityEvent)
    {
        // 進佇列前就截斷：呼叫端送來的字串再長也不會留在記憶體。
        var cut = securityEvent with
        {
            Reason = Clean(securityEvent.Reason, 100),
            SourceIp = Clean(securityEvent.SourceIp, 64),
            Subject = Clean(securityEvent.Subject, 200),
            Role = Clean(securityEvent.Role, 50),
            TenantId = Clean(securityEvent.TenantId, 200),
            TargetTenantId = Clean(securityEvent.TargetTenantId, 200),
            Method = Clean(securityEvent.Method, 10),
            Route = Clean(securityEvent.Route, 200),
            UserAgent = Clean(securityEvent.UserAgent, 256),
            Agent = Clean(securityEvent.Agent, 200),
        };

        if (!_channel.Writer.TryWrite(new QueuedSecurityEvent(cut, _clock.GetUtcNow())))
            CountDropped(1);
    }

    // 資料庫存不下 U+0000 與落單的代理字元；一筆寫不進去會讓整批遺失。
    private static string? Clean(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
            return null;

        var length = Math.Min(value.Length, maxLength);
        if (char.IsHighSurrogate(value[length - 1]))
            length--;

        var storable = true;
        for (var i = 0; i < length && storable; i++)
        {
            if (char.IsHighSurrogate(value[i]) && i + 1 < length && char.IsLowSurrogate(value[i + 1]))
                i++;
            else
                storable = !char.IsControl(value[i]) && !char.IsSurrogate(value[i]);
        }

        if (storable)
            return length == value.Length ? value : value[..length];

        return string.Create(length, value, static (span, source) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = char.IsControl(source[i]) || char.IsSurrogate(source[i]) ? '?' : source[i];
        });
    }
}
