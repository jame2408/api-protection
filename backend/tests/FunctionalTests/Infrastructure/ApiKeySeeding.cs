using ApiKeyManagement.FunctionalTests.Signatures;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using Microsoft.Extensions.DependencyInjection;
using AccessPolicyEntity = ApiKeyManagement.AccessPolicy.Domain.AccessPolicy;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>
/// Shared aliased-seed-key creation for Given steps that need a bare ApiKey row as a starting
/// point. The key's tenant and consumer are seeded with it: validation refuses a key without a
/// tenant, and rotation needs both.
/// </summary>
public static class ApiKeySeeding
{
    private static void SeedOwnerOfKey(this FunctionalTestContext ctx, string consumerId)
    {
        ctx.AddSeedTenant(ctx.CurrentTenantId);
        ctx.AddSeedConsumer(consumerId, ctx.CurrentTenantId);
    }

    public static ApiKey AddSeedSignatureKey(
        this FunctionalTestContext ctx, string keyAlias, TestSigner signer, string scope, string consumerId,
        string environment = "Production")
    {
        var db = ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        ctx.SeedOwnerOfKey(consumerId);
        var keyId = Guid.NewGuid();
        var policy = AccessPolicyEntity.CreateDefault(keyId, ctx.CurrentTenantId, DateTimeOffset.UtcNow);
        var key = ApiKey.CreateSigned(
            consumerId, ctx.CurrentTenantId, keyAlias, environment, [scope], DateTimeOffset.UtcNow.AddDays(30),
            policy.Id, signer.PublicKeySpki, signer.Thumbprint, keyId);

        policy.ClearDomainEvents();
        key.ClearDomainEvents();
        db.ApiKeys.Add(key);
        db.AccessPolicies.Add(policy);
        ctx.SeededKeys[keyAlias] = key.Id;

        return key;
    }

    /// <summary>
    /// Creates and adds an ApiKey (environment "Production", scopes ["seed:read"] unless
    /// <paramref name="scopes"/> overrides it) to the scenario's DbContext and, unless
    /// <paramref name="register"/> is false, registers it under <paramref name="keyAlias"/> in
    /// ctx.SeededKeys / ctx.SeededRawKeys. Does not call SaveChangesAsync — the caller owns the
    /// save (and any post-seed CurrentValue overrides needed to bypass ApiKey's other private
    /// setters, e.g. SuccessorKeyId/PredecessorKeyId/LockRuleId — those still aren't parameters
    /// here, since only Status and Scopes are common enough across Given steps to warrant one).
    /// </summary>
    /// <param name="withPolicy">
    /// Also seeds the key's default AccessPolicy, linked in both directions (as production
    /// does). Pass false only for scenarios about a key without any associated policy.
    /// </param>
    /// <param name="status">
    /// ApiKey.Status is `private set` — ApiKey.Create() always produces Active, and several Given
    /// steps across this test suite need to seed a key already in a different status (Locked,
    /// Suspended, Expired, Revoked, Rotating). Each used to repeat its own
    /// `Db.Entry(key).Property(k => k.Status).CurrentValue = ...` bypass plus near-identical
    /// comment explaining the `private set` workaround; that bypass now lives here once. Only
    /// applied when non-Active, so the common case (no override needed) never touches Status via
    /// EF's CurrentValue at all — Active is already Create()'s own result.
    /// </param>
    /// <param name="scopes">
    /// Overrides the default ["seed:read"] scopes list. Unlike <paramref name="status"/>, no EF
    /// CurrentValue bypass needed — Scopes has a normal private setter that ApiKey.Create()'s own
    /// constructor call already sets, so this flows straight through as a Create() argument.
    /// Placed last (after the existing 2026-07-26 <paramref name="status"/> parameter) so every
    /// existing call site stays untouched.
    /// </param>
    public static ApiKey AddSeedKey(
        this FunctionalTestContext ctx,
        string keyAlias,
        string consumerId = "any-consumer",
        DateTimeOffset? expiresAt = null,
        bool register = true,
        ApiKeyStatus status = ApiKeyStatus.Active,
        IReadOnlyList<string>? scopes = null,
        bool withPolicy = true,
        string environment = "Production")
    {
        var db = ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        var hasher = ctx.ServiceScope!.ServiceProvider.GetRequiredService<IApiKeyHasher>();
        ctx.SeedOwnerOfKey(consumerId);

        var keyId = Guid.NewGuid();
        var policy = AccessPolicyEntity.CreateDefault(keyId, ctx.CurrentTenantId, DateTimeOffset.UtcNow);

        var (key, rawKey) = ApiKey.Create(
            consumerId: consumerId,
            tenantId: ctx.CurrentTenantId,
            name: keyAlias,
            environment: environment,
            scopes: scopes ?? ["seed:read"],
            expiresAt: expiresAt ?? DateTimeOffset.UtcNow.AddDays(30),
            policyId: policy.Id,
            hasher: hasher,
            id: keyId);

        db.ApiKeys.Add(key);
        if (withPolicy)
        {
            // seed 的事件是雜訊：掃描類場景斷言 outbox 只含 KeyCreated 這類 seed 事件。
            policy.ClearDomainEvents();
            db.AccessPolicies.Add(policy);
        }

        if (status != ApiKeyStatus.Active)
        {
            db.Entry(key).Property(k => k.Status).CurrentValue = status;
        }

        if (register)
        {
            ctx.SeededKeys[keyAlias] = key.Id;
            ctx.SeededRawKeys[keyAlias] = rawKey;
        }

        return key;
    }
}
