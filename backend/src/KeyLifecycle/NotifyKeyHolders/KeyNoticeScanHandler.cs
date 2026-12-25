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
/// message is repeated after a failure but not after a restart or on another replica.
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
        var expiring = await NotifyExpiringAsync(current.KeyExpiryNoticeDays, now, cancel);

        if (current.UnusedKeyNoticeDays == 0)
            return new KeyNoticeScanResponse(expiring, 0, 0);

        var idleBefore = now.AddDays(-current.UnusedKeyNoticeDays);
        var warnings = new List<string>();
        var conflicted = new List<Guid>();
        var suspended = current.SuspendUnusedKeys
            ? await SuspendUnusedAsync(current.UnusedKeyNoticeDays, idleBefore, now, warnings, conflicted, cancel)
            : 0;
        var unused = await NotifyUnusedAsync(current, idleBefore, now, cancel);

        return new KeyNoticeScanResponse(expiring, unused, suspended)
        {
            Warnings = warnings,
            ConflictedKeyIds = conflicted,
        };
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
        var due = await notices.ListUnusedToAnnounceAsync(idleBefore, KeysPerRound, cancel);

        return await TellAsync(
            due,
            (tenantId, keys) => KeyNotifications.Unused(
                tenantId, keys, current.UnusedKeyNoticeDays,
                current.SuspendUnusedKeys ? SuspensionGrace.Days : null),
            keys => notices.MarkUnusedNotifiedAsync(keys.Select(k => k.KeyId).ToList(), now, cancel),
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
        int unusedDays, DateTimeOffset idleBefore, DateTimeOffset now, List<string> warnings,
        List<Guid> conflicted, CancellationToken cancel)
    {
        var due = await notices.ListUnusedToSuspendAsync(idleBefore, now - SuspensionGrace, KeysPerRound, cancel);
        if (due.Count == 0)
            return 0;

        if (!await notices.AnyUsageSinceAsync(now - TelemetryProofWindow, cancel))
        {
            warnings.Add(
                $"No key has been recorded as used in the last 24 hours; {due.Count} unused keys were not suspended");
            return 0;
        }

        var reason = $"超過 {unusedDays} 天未使用，通知後 {SuspensionGrace.Days} 天仍未使用";
        var suspended = 0;
        foreach (var candidate in due)
        {
            var key = await keyRepository.GetByIdAsync(candidate.KeyId, candidate.TenantId, cancel);
            if (key?.Status != ApiKeyStatus.Active)
                continue;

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
