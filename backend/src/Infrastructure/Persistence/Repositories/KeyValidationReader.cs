using ApiKeyManagement.AccessPolicy.Application;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class KeyValidationReader(AppDbContext db) : IKeyValidationReader
{
    private sealed record Row(ApiKey Key, AccessPolicy.Domain.AccessPolicy? Policy, bool SignatureRequired);

    // 每個請求都跑一次：預先編譯，省去每次比對查詢快取的成本。
    private static readonly Func<AppDbContext, string, CancellationToken, Task<Row?>> ByHash =
        EF.CompileAsyncQuery((AppDbContext context, string keyHash, CancellationToken cancel) =>
            (from key in context.ApiKeys.AsNoTracking()
             where key.KeyHash == keyHash
             join policy in context.AccessPolicies
                 on new { KeyId = key.Id, key.TenantId } equals new { policy.KeyId, policy.TenantId } into policies
             from policy in policies.DefaultIfEmpty()
             select new Row(
                 key,
                 policy,
                 context.ScopeRegistryEntries.Any(
                     s => s.RequiresSignature && EF.Functions.JsonExists(key.Scopes, s.ScopeName))))
            .FirstOrDefault());

    private static readonly Func<AppDbContext, Guid, CancellationToken, Task<Row?>> ById =
        EF.CompileAsyncQuery((AppDbContext context, Guid keyId, CancellationToken cancel) =>
            (from key in context.ApiKeys.AsNoTracking()
             where key.Id == keyId
             join policy in context.AccessPolicies
                 on new { KeyId = key.Id, key.TenantId } equals new { policy.KeyId, policy.TenantId } into policies
             from policy in policies.DefaultIfEmpty()
             select new Row(
                 key,
                 policy,
                 context.ScopeRegistryEntries.Any(
                     s => s.RequiresSignature && EF.Functions.JsonExists(key.Scopes, s.ScopeName))))
            .FirstOrDefault());

    public async Task<KeyValidationView?> FindByHashAsync(
        string keyHash, string sourceIp, CancellationToken cancel = default)
        => ToView(await ByHash(db, keyHash, cancel), sourceIp);

    public async Task<KeyValidationView?> FindByIdAsync(
        Guid keyId, string sourceIp, CancellationToken cancel = default)
        => ToView(await ById(db, keyId, cancel), sourceIp);

    private static KeyValidationView? ToView(Row? row, string sourceIp)
        => row is null
            ? null
            : new KeyValidationView(
                row.Key,
                row.Policy is null ? null : AccessPolicyDecisions.For(row.Policy, sourceIp),
                row.SignatureRequired);
}
