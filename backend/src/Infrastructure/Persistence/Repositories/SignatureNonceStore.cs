using ApiKeyManagement.KeyLifecycle.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class SignatureNonceStore(AppDbContext db) : ISignatureNonceStore
{
    // 清理端與驗證端可能是時鐘不同的兩個實例：多留這段時間，寧可晚刪。
    private static readonly TimeSpan ClockDriftMargin = TimeSpan.FromSeconds(60);

    public async Task<bool> TryUseAsync(
        Guid keyId, string nonce, DateTimeOffset expiresAt, CancellationToken cancel = default)
        // 主鍵決定勝負：先查後寫會讓並行的重送都通過。
        => await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "SignatureNonces" ("KeyId", "Nonce", "ExpiresAt")
            VALUES ({keyId}, {nonce}, {expiresAt})
            ON CONFLICT DO NOTHING
            """,
            cancel) == 1;

    public Task<bool> IsUsedAsync(Guid keyId, string nonce, CancellationToken cancel = default)
        => db.SignatureNonces.AnyAsync(n => n.KeyId == keyId && n.Nonce == nonce, cancel);

    /// <summary>Removes nonces whose signatures can no longer be accepted by any instance.</summary>
    public Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancel = default)
    {
        var cutoff = now.ToUniversalTime() - ClockDriftMargin;

        return db.SignatureNonces.Where(n => n.ExpiresAt < cutoff).ExecuteDeleteAsync(cancel);
    }
}
