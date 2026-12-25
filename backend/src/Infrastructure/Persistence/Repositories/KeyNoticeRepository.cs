using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class KeyNoticeRepository(AppDbContext db) : IKeyNoticeRepository
{
    private sealed class Idle
    {
        public required ApiKey Key { get; init; }
        public KeyNotice? Notice { get; init; }

        /// <summary>The last use, or the creation of a key never used.</summary>
        public DateTimeOffset LastActive { get; init; }

        public DateTimeOffset? LastUsedAt { get; init; }
    }

    public async Task<IReadOnlyList<NoticeKey>> ListExpiringAsync(
        DateTimeOffset now, int noticeDays, int? finalDays, int take, CancellationToken cancel = default)
    {
        var from = now.ToUniversalTime();
        var until = from.AddDays(noticeDays);
        // 沒有最後一次提醒時，這個上限讓第二個條件永遠不成立。
        var finalUntil = finalDays is { } days ? from.AddDays(days) : from;
        var final = finalDays ?? 0;

        return await (
                from key in db.ApiKeys.AsNoTracking()
                where key.Status != ApiKeyStatus.Revoked && key.Status != ApiKeyStatus.Expired
                    && key.SuccessorKeyId == null && key.ExpiresAt > @from && key.ExpiresAt <= until
                join notice in db.KeyNotices on key.Id equals notice.KeyId into found
                from notice in found.DefaultIfEmpty()
                where notice == null || notice.ExpiryNoticeDays == null || notice.ExpiryNoticeDays > noticeDays
                    || (key.ExpiresAt <= finalUntil && notice.ExpiryNoticeDays > final)
                orderby key.ExpiresAt, key.Id
                select new NoticeKey(key.Id, key.TenantId, key.ConsumerId, key.Name, key.ExpiresAt, null))
            .Take(take)
            .ToListAsync(cancel);
    }

    public async Task MarkExpiryNotifiedAsync(
        IReadOnlyCollection<Guid> keyIds, int noticeDays, CancellationToken cancel = default)
    {
        var ids = keyIds.ToArray();
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "KeyNotices" ("KeyId", "ExpiryNoticeDays")
            SELECT id, {noticeDays} FROM unnest({ids}) AS id
            ON CONFLICT ("KeyId") DO UPDATE SET "ExpiryNoticeDays" = EXCLUDED."ExpiryNoticeDays"
            """,
            cancel);
    }

    public Task<IReadOnlyList<NoticeKey>> ListUnusedToAnnounceAsync(
        DateTimeOffset idleBefore, bool warningOfSuspension, int take, CancellationToken cancel = default)
    {
        var unused = Unused(idleBefore);

        return ListAsync(
            warningOfSuspension
                ? unused.Where(k => k.Notice == null
                    || k.Notice.SuspensionWarnedAt == null
                    || k.Notice.SuspensionWarnedAt < k.LastActive
                    || k.Notice.SuspensionWarnedAt < k.Notice.IdleSince)
                : unused.Where(k => k.Notice == null
                    || k.Notice.UnusedNotifiedAt == null
                    || k.Notice.UnusedNotifiedAt < k.LastActive
                    || k.Notice.UnusedNotifiedAt < k.Notice.IdleSince),
            take, cancel);
    }

    public async Task MarkUnusedNotifiedAsync(
        IReadOnlyCollection<Guid> keyIds, DateTimeOffset at, bool warnedOfSuspension,
        CancellationToken cancel = default)
    {
        var ids = keyIds.ToArray();
        var notifiedAt = at.ToUniversalTime();
        // 沒有預告的通知不動原本的預告時間。
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "KeyNotices" ("KeyId", "UnusedNotifiedAt", "SuspensionWarnedAt")
            SELECT id, {notifiedAt}, CASE WHEN {warnedOfSuspension} THEN {notifiedAt} END
            FROM unnest({ids}) AS id
            ON CONFLICT ("KeyId") DO UPDATE SET
                "UnusedNotifiedAt" = EXCLUDED."UnusedNotifiedAt",
                "SuspensionWarnedAt" = COALESCE(EXCLUDED."SuspensionWarnedAt", "KeyNotices"."SuspensionWarnedAt")
            """,
            cancel);
    }

    public Task<IReadOnlyList<NoticeKey>> ListUnusedToSuspendAsync(
        DateTimeOffset idleBefore, DateTimeOffset warnedBefore, int take, CancellationToken cancel = default)
    {
        var latest = warnedBefore.ToUniversalTime();

        return ListAsync(
            Unused(idleBefore).Where(k => k.Notice != null
                && k.Notice.SuspensionWarnedAt <= latest
                && k.Notice.SuspensionWarnedAt >= k.LastActive
                && (k.Notice.IdleSince == null || k.Notice.SuspensionWarnedAt >= k.Notice.IdleSince)),
            take, cancel);
    }

    public Task<bool> AnyUsageSinceAsync(DateTimeOffset since, CancellationToken cancel = default)
    {
        var from = since.ToUniversalTime();

        return db.ApiKeyUsage.AnyAsync(u => u.LastUsedAt >= from, cancel);
    }

    public Task<KeyNotice?> FindAsync(Guid keyId, CancellationToken cancel = default)
        => db.KeyNotices.FirstOrDefaultAsync(n => n.KeyId == keyId, cancel);

    public async Task<IReadOnlyList<NoticeKey>> ListUnannouncedSuspensionsAsync(
        int take, CancellationToken cancel = default)
        => await (
                from notice in db.KeyNotices.AsNoTracking()
                where notice.SuspensionUnannouncedSince != null
                join key in db.ApiKeys on notice.KeyId equals key.Id
                where key.Status == ApiKeyStatus.Suspended
                join usage in db.ApiKeyUsage on key.Id equals usage.KeyId into usages
                from usage in usages.DefaultIfEmpty()
                orderby notice.SuspensionUnannouncedSince, key.Id
                select new NoticeKey(
                    key.Id, key.TenantId, key.ConsumerId, key.Name, key.ExpiresAt,
                    (DateTimeOffset?)usage.LastUsedAt))
            .Take(take)
            .ToListAsync(cancel);

    public Task MarkSuspensionsAnnouncedAsync(
        IReadOnlyCollection<Guid> keyIds, CancellationToken cancel = default)
    {
        var ids = keyIds.ToArray();

        return db.KeyNotices
            .Where(n => ids.Contains(n.KeyId))
            .ExecuteUpdateAsync(
                set => set.SetProperty(n => n.SuspensionUnannouncedSince, (DateTimeOffset?)null), cancel);
    }

    public Task<KeyNoticeScanState?> FindScanStateAsync(CancellationToken cancel = default)
        => db.KeyNoticeScanStates.FirstOrDefaultAsync(cancel);

    public void Add(KeyNoticeScanState state) => db.KeyNoticeScanStates.Add(state);

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);

    public async Task RestartIdlePeriodAsync(Guid keyId, DateTimeOffset now, CancellationToken cancel = default)
    {
        var since = now.ToUniversalTime();
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "KeyNotices" ("KeyId", "IdleSince") VALUES ({keyId}, {since})
            ON CONFLICT ("KeyId")
            DO UPDATE SET "IdleSince" = EXCLUDED."IdleSince", "SuspensionUnannouncedSince" = NULL
            """,
            cancel);
    }

    // 暫停中租戶的金鑰驗證本來就失敗，沒有使用紀錄不代表沒人要用。
    private IQueryable<Idle> Unused(DateTimeOffset idleBefore)
    {
        var cutoff = idleBefore.ToUniversalTime();

        return from key in db.ApiKeys.AsNoTracking()
               where key.Status == ApiKeyStatus.Active
                   && !db.Tenants.Any(t => t.Id == key.TenantId && t.Status == TenantStatus.Suspended)
               join usage in db.ApiKeyUsage on key.Id equals usage.KeyId into usages
               from usage in usages.DefaultIfEmpty()
               join notice in db.KeyNotices on key.Id equals notice.KeyId into found
               from notice in found.DefaultIfEmpty()
               let lastActive = (DateTimeOffset?)usage.LastUsedAt ?? key.CreatedAt
               where lastActive <= cutoff
                   && (notice == null || notice.IdleSince == null || notice.IdleSince <= cutoff)
               select new Idle
               {
                   Key = key,
                   Notice = notice,
                   LastActive = lastActive,
                   LastUsedAt = (DateTimeOffset?)usage.LastUsedAt,
               };
    }

    private static async Task<IReadOnlyList<NoticeKey>> ListAsync(
        IQueryable<Idle> keys, int take, CancellationToken cancel)
        => await keys
            .OrderBy(k => k.LastActive).ThenBy(k => k.Key.Id)
            .Take(take)
            .Select(k => new NoticeKey(
                k.Key.Id, k.Key.TenantId, k.Key.ConsumerId, k.Key.Name, k.Key.ExpiresAt, k.LastUsedAt))
            .ToListAsync(cancel);
}
