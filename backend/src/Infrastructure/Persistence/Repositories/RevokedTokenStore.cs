using System.Security.Cryptography;
using System.Text;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class RevokedTokenStore(AppDbContext db) : IRevokedTokens
{
    // 驗證端在 exp 之後仍接受權杖這麼久（JWT 驗證的預設時鐘容許值）。
    private static readonly TimeSpan ValidationClockSkew = TimeSpan.FromMinutes(5);

    // 清理端與驗證端可能是時鐘不同的兩個實例：多留這段時間，寧可晚刪。
    private static readonly TimeSpan ClockDriftMargin = TimeSpan.FromSeconds(60);

    // IdP 的時鐘可能比本服務快：登出後這段時間內簽發的權杖一併拒絕。
    private static readonly TimeSpan IssuerClockLead = TimeSpan.FromSeconds(60);

    public async Task RevokeAsync(string token, DateTimeOffset expiresAt, CancellationToken cancel = default)
    {
        var hash = Hash(token);
        var expiry = expiresAt.ToUniversalTime();

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "RevokedTokens" ("Hash", "ExpiresAt")
            VALUES ({hash}, {expiry})
            ON CONFLICT DO NOTHING
            """,
            cancel);
    }

    public async Task<TokenRefusal> CheckAsync(
        string token, string subject, DateTimeOffset? issuedAt, CancellationToken cancel = default)
    {
        var hash = Hash(token);
        // 簽發時間不晚於「登出時刻＋容許值」即拒絕；沒有 iat 時只要有登出紀錄就拒絕。
        var earliest = issuedAt is { } at ? at.ToUniversalTime() - IssuerClockLead : DateTimeOffset.MinValue;

        var refusal = await db.Database
            .SqlQuery<int>(
                $"""
                SELECT CASE
                    WHEN EXISTS (SELECT 1 FROM "RevokedTokens" WHERE "Hash" = {hash}) THEN 1
                    WHEN EXISTS (SELECT 1 FROM "SignedOutUsers"
                                 WHERE "Subject" = {subject} AND "RevokedBefore" >= {earliest}) THEN 2
                    ELSE 0
                END AS "Value"
                """)
            .ToListAsync(cancel);

        return (TokenRefusal)refusal[0];
    }

    /// <summary>Removes tokens no instance would accept any more.</summary>
    public Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancel = default)
    {
        var cutoff = now.ToUniversalTime() - ValidationClockSkew - ClockDriftMargin;

        return db.RevokedTokens.Where(t => t.ExpiresAt < cutoff).ExecuteDeleteAsync(cancel);
    }

    // 只雜湊 header.payload：同一份簽章可以有不只一種寫法（base64url 的多餘位元、ECDSA 的 (r, n−s)）。
    private static byte[] Hash(string token)
        => SHA256.HashData(Encoding.UTF8.GetBytes(token[..token.LastIndexOf('.')]));
}
