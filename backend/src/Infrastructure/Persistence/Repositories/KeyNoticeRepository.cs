using ApiKeyManagement.KeyLifecycle.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class KeyNoticeRepository(AppDbContext db) : IKeyNoticeRepository
{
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
                select new NoticeKey(key.Id, key.TenantId, key.ConsumerId, key.Name, key.ExpiresAt))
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
}
