using System.Globalization;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Domain.Exceptions;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.NotifyKeyHolders;

public sealed record KeyNoticeScanResponse(int ExpiryKeysNotified, int UnusedKeysNotified, int KeysSuspended)
{
    /// <summary>What was held back in this round, for the caller to log.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public IReadOnlyList<Guid> ConflictedKeyIds { get; init; } = [];
}

public interface IKeyNoticeScanHandler
{
    Task<Result<KeyNoticeScanResponse, Failure>> HandleAsync(CancellationToken cancel = default);
}

/// <summary>
/// One round of telling key holders what needs their attention, and of suspending keys left unused after
/// they were told. What has been said is kept in the database and only after it got through, so that a
/// message is repeated after a failure but not after a restart or on another replica. Without a channel
/// that reaches people, only the watch for telemetry outages runs.
/// </summary>
public class KeyNoticeScanHandler(
    IKeyNoticeRepository notices,
    IApiKeyRepository keyRepository,
    IPlatformSettingsReader settings,
    INotificationSender notificationSender,
    TimeProvider clock
) : IKeyNoticeScanHandler
{
    private const int FinalExpiryNoticeDays = 7;

    // 一輪的量有上限，其餘下一輪處理。
    private const int KeysPerRound = 1000;

    private static readonly TimeSpan SuspensionGrace = TimeSpan.FromDays(14);

    // 這段時間內全平台沒有任何使用紀錄，多半是遙測壞了，不是金鑰都沒人用。
    private static readonly TimeSpan TelemetryProofWindow = TimeSpan.FromHours(24);

    private static readonly Actor UnusedKeyActor = new(ActorType.System, "unused-key-scan", "Unused Key Scan");

    public async Task<Result<KeyNoticeScanResponse, Failure>> HandleAsync(CancellationToken cancel = default)
    {
        var current = await settings.ReadAsync(cancel);
        var now = clock.GetUtcNow();
        // 每輪都記，與開關、有沒有待暫停的金鑰無關：之後才打開或才到期限的，也要知道中斷過。
        var distrust = await RecordRoundAsync(now, cancel);
        // 沒有人會收到時什麼都不記：補設通道後照常通知，暫停的 14 天從那時起算。
        if (!notificationSender.ReachesPeople)
            return new KeyNoticeScanResponse(0, 0, 0);

        var expiring = await NotifyExpiringAsync(current.KeyExpiryNoticeDays, now, cancel);

        var unused = 0;
        var suspended = 0;
        var warnings = new List<string>();
        var conflicted = new List<Guid>();
        if (current.UnusedKeyNoticeDays > 0)
        {
            var idleBefore = now.AddDays(-current.UnusedKeyNoticeDays);
            if (current.SuspendUnusedKeys)
            {
                suspended = await SuspendUnusedAsync(
                    current.UnusedKeyNoticeDays, idleBefore, now, distrust, warnings, conflicted, cancel);
            }

            unused = await NotifyUnusedAsync(current, idleBefore, now, cancel);
        }

        // 與設定無關：已經暫停的金鑰一定要讓租戶知道。
        await AnnounceSuspensionsAsync(cancel);

        return new KeyNoticeScanResponse(expiring, unused, suspended)
        {
            Warnings = warnings,
            ConflictedKeyIds = conflicted,
        };
    }

    /// <returns>Why the usage records cannot be relied on for suspending now; null when they can.</returns>
    private async Task<string?> RecordRoundAsync(
        DateTimeOffset now, CancellationToken cancel)
    {
        var recent = await notices.AnyUsageSinceAsync(now - TelemetryProofWindow, cancel);
        // 從來沒有任何使用紀錄（全新環境）不算中斷。
        var silent = !recent && await notices.AnyUsageSinceAsync(DateTimeOffset.MinValue, cancel);

        var state = await notices.FindScanStateAsync(cancel);
        if (state is null)
        {
            state = KeyNoticeScanState.Start(now);
            notices.Add(state);
        }

        state.Record(now, silent);
        await notices.SaveChangesAsync(cancel);

        if (!recent)
            return "no key has been recorded as used in the last 24 hours";

        // 中斷期間送出的通知，低頻的金鑰可能還沒機會在恢復後留下紀錄。
        return state.LastOutageAt is { } outage && now - outage < SuspensionGrace
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"usage recording was interrupted as of {outage.UtcDateTime:yyyy-MM-dd HH:mm} UTC, less than {SuspensionGrace.Days} days ago")
            : null;
    }

    private async Task AnnounceSuspensionsAsync(CancellationToken cancel)
    {
        var due = await notices.ListUnannouncedSuspensionsAsync(KeysPerRound, cancel);
        await TellAsync(
            due,
            (tenantId, keys) => KeyNotifications.Suspended(tenantId, keys, SuspensionGrace.Days),
            keys => notices.MarkSuspensionsAnnouncedAsync(keys.Select(k => k.KeyId).ToList(), cancel),
            cancel);
    }

    private async Task<int> NotifyExpiringAsync(int noticeDays, DateTimeOffset now, CancellationToken cancel)
    {
        if (noticeDays == 0)
            return 0;

        int? finalDays = noticeDays > FinalExpiryNoticeDays ? FinalExpiryNoticeDays : null;
        var due = await notices.ListExpiringAsync(now, noticeDays, finalDays, KeysPerRound, cancel);

        return await TellAsync(due, KeyNotifications.Expiring, MarkAsync, cancel);

        // 已進入最後一段的金鑰記為最後一次，之後不再提醒。
        async Task MarkAsync(IReadOnlyList<NoticeKey> keys)
        {
            var stages = keys.ToLookup(
                k => finalDays is { } days && k.ExpiresAt <= now.AddDays(days) ? days : noticeDays);
            foreach (var stage in stages)
                await notices.MarkExpiryNotifiedAsync(stage.Select(k => k.KeyId).ToList(), stage.Key, cancel);
        }
    }

    private async Task<int> NotifyUnusedAsync(
        PlatformSettingsSnapshot current, DateTimeOffset idleBefore, DateTimeOffset now, CancellationToken cancel)
    {
        // 開關打開後，只收過一般通知的金鑰要再通知一次，講清楚會暫停。
        var warning = current.SuspendUnusedKeys;
        var due = await notices.ListUnusedToAnnounceAsync(idleBefore, warning, KeysPerRound, cancel);

        return await TellAsync(
            due,
            (tenantId, keys) => KeyNotifications.Unused(
                tenantId, keys, current.UnusedKeyNoticeDays,
                warning ? SuspensionGrace.Days : null),
            keys => notices.MarkUnusedNotifiedAsync(keys.Select(k => k.KeyId).ToList(), now, warning, cancel),
            cancel);
    }

    /// <summary>One message per tenant; its keys are recorded only once it got through.</summary>
    private async Task<int> TellAsync(
        IReadOnlyList<NoticeKey> due, Func<string, IReadOnlyList<NoticeKey>, Notification> message,
        Func<IReadOnlyList<NoticeKey>, Task> record, CancellationToken cancel)
    {
        var told = 0;
        foreach (var tenant in due.GroupBy(k => k.TenantId))
        {
            var keys = tenant.ToList();
            if (!await notificationSender.SendAsync(message(tenant.Key, keys), cancel))
                continue;

            await record(keys);
            told += keys.Count;
        }

        return told;
    }

    // 由系統暫停：不走 SuspendKeyHandler（只收人為操作，ADR-024 §2），且是租戶管理員可以自行恢復的層級。
    private async Task<int> SuspendUnusedAsync(
        int unusedDays, DateTimeOffset idleBefore, DateTimeOffset now, string? distrust, List<string> warnings,
        List<Guid> conflicted, CancellationToken cancel)
    {
        var due = await notices.ListUnusedToSuspendAsync(idleBefore, now - SuspensionGrace, KeysPerRound, cancel);
        if (due.Count == 0)
            return 0;

        if (distrust is not null)
        {
            warnings.Add($"{due.Count} unused keys were not suspended: {distrust}");
            return 0;
        }

        var reason = $"超過 {unusedDays} 天未使用，通知後 {SuspensionGrace.Days} 天仍未使用";
        var suspended = 0;
        foreach (var candidate in due)
        {
            var key = await keyRepository.GetByIdAsync(candidate.KeyId, candidate.TenantId, cancel);
            if (key?.Status != ApiKeyStatus.Active)
                continue;

            // 待通知的記號與暫停同一次存檔：暫停成立就一定會通知，寫入衝突則兩者都不留。
            (await notices.FindAsync(candidate.KeyId, cancel))!.SuspendedAsUnused(now);
            key.Suspend(reason, UnusedKeyActor, bySecurity: false);
            try
            {
                await keyRepository.UpdateAsync(key, cancel);
                suspended++;
            }
            catch (KeyWriteConflictException)
            {
                // 下一輪會再撿到。
                conflicted.Add(candidate.KeyId);
            }
        }

        return suspended;
    }
}
