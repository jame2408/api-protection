using ApiKeyManagement.AccessPolicy.Application;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class KeyValidationReader(AppDbContext db) : IKeyValidationReader
{
    private sealed record Row(
        ApiKey Key, AccessPolicy.Domain.AccessPolicy? Policy, bool SignatureRequired, bool TenantBlocked);

    // 每個請求都跑一次：預先編譯，省去每次比對查詢快取的成本。
    private static readonly Func<AppDbContext, string, CancellationToken, Task<Row?>> ByHash =
        EF.CompileAsyncQuery((AppDbContext context, string keyHash, CancellationToken cancel) =>
            (from key in context.ApiKeys.AsNoTracking()
             where key.KeyHash == keyHash
             join policy in context.AccessPolicies
                 on new { KeyId = key.Id, key.TenantId } equals new { policy.KeyId, policy.TenantId } into policies
             from policy in policies.DefaultIfEmpty()
             join tenant in context.Tenants on key.TenantId equals tenant.Id into tenants
             from tenant in tenants.DefaultIfEmpty()
             select new Row(
                 key,
                 policy,
                 context.ScopeRegistryEntries.Any(
                     s => s.RequiresSignature && JsonbFunctions.IsOneOf(s.ScopeName, key.Scopes)),
                 // 沒有設定列就是預設值（停用）；租戶查無資料一律擋下。
                 tenant == null
                     || (tenant.Status == TenantStatus.Suspended
                         && !context.PlatformSettings.Any(s => !s.SuspendedTenantBlocksKeys))))
            .FirstOrDefault());

    private static readonly Func<AppDbContext, Guid, CancellationToken, Task<Row?>> ById =
        EF.CompileAsyncQuery((AppDbContext context, Guid keyId, CancellationToken cancel) =>
            (from key in context.ApiKeys.AsNoTracking()
             where key.Id == keyId
             join policy in context.AccessPolicies
                 on new { KeyId = key.Id, key.TenantId } equals new { policy.KeyId, policy.TenantId } into policies
             from policy in policies.DefaultIfEmpty()
             join tenant in context.Tenants on key.TenantId equals tenant.Id into tenants
             from tenant in tenants.DefaultIfEmpty()
             select new Row(
                 key,
                 policy,
                 context.ScopeRegistryEntries.Any(
                     s => s.RequiresSignature && JsonbFunctions.IsOneOf(s.ScopeName, key.Scopes)),
                 tenant == null
                     || (tenant.Status == TenantStatus.Suspended
                         && !context.PlatformSettings.Any(s => !s.SuspendedTenantBlocksKeys))))
            .FirstOrDefault());

    public async Task<KeyValidationView?> FindByHashAsync(string keyHash, CancellationToken cancel = default)
        => ToView(await ByHash(db, keyHash, cancel));

    public async Task<KeyValidationView?> FindByIdAsync(Guid keyId, CancellationToken cancel = default)
        => ToView(await ById(db, keyId, cancel));

    private static KeyValidationView? ToView(Row? row)
        => row is null
            ? null
            : new KeyValidationView(
                row.Key,
                row.Policy is null ? null : new AccessPolicyRules(row.Policy),
                row.SignatureRequired,
                row.TenantBlocked);
}
