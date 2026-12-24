using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.Security;

/// <summary>
/// Lets one instance open at most <see cref="MaxGroups"/> rows per minute and type; the rest share an
/// overflow row, so that a caller varying its address cannot fill the database.
/// </summary>
public sealed class SecurityEventGroupLimit
{
    public const int MaxGroups = 500;

    private readonly Lock _lock = new();
    private readonly Dictionary<(DateTimeOffset Minute, string Type), HashSet<Guid>> _admitted = [];

    public bool TryAdmit(DateTimeOffset minute, string type, Guid group)
    {
        lock (_lock)
        {
            if (!_admitted.TryGetValue((minute, type), out var groups))
            {
                foreach (var old in _admitted.Keys.Where(k => k.Minute < minute.AddMinutes(-2)).ToList())
                    _admitted.Remove(old);
                _admitted[(minute, type)] = groups = [];
            }

            return groups.Contains(group) || (groups.Count < MaxGroups && groups.Add(group));
        }
    }
}

/// <summary>
/// Drains the buffer into the database, counting occurrences per minute and dimensions. A batch that
/// cannot be written is dropped.
/// </summary>
public sealed partial class SecurityEventWriter(
    SecurityEventChannel channel,
    SecurityEventGroupLimit limit,
    AppDbContext db,
    ILogger<SecurityEventWriter> logger)
{
    private const int BatchSize = 1000;
    private const string OverflowReason = "overflow";

    private sealed class Row(Guid id, SecurityEvent securityEvent, DateTimeOffset at)
    {
        public Guid Id { get; } = id;
        public SecurityEvent Event { get; } = securityEvent;
        public long Count { get; set; }
        public DateTimeOffset First { get; set; } = at;
        public DateTimeOffset Last { get; set; } = at;
    }

    public async Task FlushAsync(CancellationToken cancel = default)
    {
        var rows = new Dictionary<Guid, Row>();
        while (true)
        {
            for (var read = 0; read < BatchSize && channel.Reader.TryRead(out var queued); read++)
                Add(rows, queued);
            if (rows.Count == 0)
                return;

            try
            {
                // 固定寫入順序，避免多實例互鎖。
                await UpsertAsync([.. rows.Values.OrderBy(row => row.Id)], cancel);
            }
            catch (Exception ex) when (!cancel.IsCancellationRequested)
            {
                LogDropped(logger, ex, rows.Count);
            }

            rows.Clear();
        }
    }

    private void Add(Dictionary<Guid, Row> rows, QueuedSecurityEvent queued)
    {
        var (securityEvent, at) = queued;
        at = at.ToUniversalTime();
        var minute = at.AddTicks(-(at.Ticks % TimeSpan.TicksPerMinute));
        var id = GroupOf(minute, securityEvent);
        if (!limit.TryAdmit(minute, securityEvent.Type, id))
        {
            securityEvent = new SecurityEvent(securityEvent.Type) { Reason = OverflowReason };
            id = GroupOf(minute, securityEvent);
        }

        if (!rows.TryGetValue(id, out var row))
            rows[id] = row = new Row(id, securityEvent, at);

        row.Count++;
        row.First = at < row.First ? at : row.First;
        row.Last = at > row.Last ? at : row.Last;
    }

    // 由分鐘與各維度決定主鍵：各實例算出同一列，也不需要一個欄位很寬的唯一索引。
    // 各欄位的控制字元已在進佇列時換掉，分隔字元不會混淆。
    private static Guid GroupOf(DateTimeOffset minute, SecurityEvent e)
    {
        var dimensions = string.Join(
            '\u001f', minute.Ticks.ToString(CultureInfo.InvariantCulture), e.Type, e.Reason, e.SourceIp, e.Subject,
            e.TenantId, e.TargetTenantId, e.KeyId?.ToString(), e.Method, e.Route);

        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(dimensions)).AsSpan(0, 16));
    }

    private Task<int> UpsertAsync(Row[] rows, CancellationToken cancel)
    {
        string[] Column(Func<SecurityEvent, string?> value)
            => Array.ConvertAll(rows, row => value(row.Event) ?? string.Empty);

        var ids = Array.ConvertAll(rows, row => row.Id);
        var types = Column(e => e.Type);
        var reasons = Column(e => e.Reason);
        var sourceIps = Column(e => e.SourceIp);
        var subjects = Column(e => e.Subject);
        var roles = Column(e => e.Role);
        var tenantIds = Column(e => e.TenantId);
        var targets = Column(e => e.TargetTenantId);
        var keyIds = Array.ConvertAll(rows, row => row.Event.KeyId);
        var methods = Column(e => e.Method);
        var routes = Column(e => e.Route);
        var userAgents = Column(e => e.UserAgent);
        var counts = Array.ConvertAll(rows, row => row.Count);
        var firsts = Array.ConvertAll(rows, row => row.First);
        var lasts = Array.ConvertAll(rows, row => row.Last);

        return db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "SecurityEvents" ("EventId", "Type", "Reason", "SourceIp", "Subject", "Role", "TenantId",
                "TargetTenantId", "KeyId", "Method", "Route", "UserAgent", "Count", "FirstSeenAt", "LastSeenAt")
            SELECT * FROM unnest({ids}, {types}, {reasons}, {sourceIps}, {subjects}, {roles}, {tenantIds},
                {targets}, {keyIds}, {methods}, {routes}, {userAgents}, {counts}, {firsts}, {lasts})
            ON CONFLICT ("EventId") DO UPDATE SET
                "Count" = "SecurityEvents"."Count" + EXCLUDED."Count",
                "FirstSeenAt" = LEAST("SecurityEvents"."FirstSeenAt", EXCLUDED."FirstSeenAt"),
                "LastSeenAt" = GREATEST("SecurityEvents"."LastSeenAt", EXCLUDED."LastSeenAt")
            """,
            cancel);
    }

    [LoggerMessage(LogLevel.Warning, "Dropped {Count} security event rows that could not be written")]
    private static partial void LogDropped(ILogger logger, Exception exception, int count);
}
