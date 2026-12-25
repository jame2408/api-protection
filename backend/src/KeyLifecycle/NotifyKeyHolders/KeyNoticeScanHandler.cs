using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.NotifyKeyHolders;

public sealed record KeyNoticeScanResponse(int ExpiryKeysNotified);

public interface IKeyNoticeScanHandler
{
    Task<Result<KeyNoticeScanResponse, Failure>> HandleAsync(CancellationToken cancel = default);
}

/// <summary>
/// One round of telling key holders what needs their attention. What has been said is kept in the
/// database and only after it got through, so that a message is repeated after a failure but not
/// after a restart or on another replica.
/// </summary>
public class KeyNoticeScanHandler(
    IKeyNoticeRepository notices,
    IPlatformSettingsReader settings,
    INotificationSender notificationSender,
    TimeProvider clock
) : IKeyNoticeScanHandler
{
    private const int FinalExpiryNoticeDays = 7;

    // 一輪的量有上限，其餘下一輪處理。
    private const int KeysPerRound = 1000;

    public async Task<Result<KeyNoticeScanResponse, Failure>> HandleAsync(CancellationToken cancel = default)
    {
        var current = await settings.ReadAsync(cancel);
        var now = clock.GetUtcNow();
        var expiring = await NotifyExpiringAsync(current.KeyExpiryNoticeDays, now, cancel);

        return new KeyNoticeScanResponse(expiring);
    }

    private async Task<int> NotifyExpiringAsync(int noticeDays, DateTimeOffset now, CancellationToken cancel)
    {
        if (noticeDays == 0)
            return 0;

        int? finalDays = noticeDays > FinalExpiryNoticeDays ? FinalExpiryNoticeDays : null;
        var due = await notices.ListExpiringAsync(now, noticeDays, finalDays, KeysPerRound, cancel);
        var told = 0;
        foreach (var tenant in due.GroupBy(k => k.TenantId))
        {
            var keys = tenant.ToList();
            if (!await notificationSender.SendAsync(KeyNotifications.Expiring(tenant.Key, keys), cancel))
                continue;

            // 已進入最後一段的金鑰記為最後一次，之後不再提醒。
            var stages = keys.ToLookup(
                k => finalDays is { } days && k.ExpiresAt <= now.AddDays(days) ? days : noticeDays);
            foreach (var stage in stages)
            {
                await notices.MarkExpiryNotifiedAsync(stage.Select(k => k.KeyId).ToList(), stage.Key, cancel);
            }

            told += keys.Count;
        }

        return told;
    }
}
