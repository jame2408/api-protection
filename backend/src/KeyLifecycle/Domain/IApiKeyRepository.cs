namespace ApiKeyManagement.KeyLifecycle.Domain;

public interface IApiKeyRepository
{
    Task SaveAsync(ApiKey apiKey, CancellationToken cancel = default);

    /// <summary>
    /// Runs <paramref name="action"/> in a transaction that no other caller can be in for the same
    /// consumer and environment, so count-then-insert checks hold (ADR-033 §3).
    /// </summary>
    Task<T> InConsumerScopeAsync<T>(
        string tenantId, string consumerId, string environment, Func<Task<T>> action,
        CancellationToken cancel = default);
    /// <summary>
    /// Holds the grant's lock until the current transaction ends, so issuing a key and revoking
    /// the grant cannot overlap (ADR-035 §4).
    /// </summary>
    Task LockGrantAsync(Guid grantId, CancellationToken cancel = default);

    /// <summary>Tracked.</summary>
    Task<IReadOnlyList<ApiKey>> GetNonTerminalByGrantAsync(
        Guid grantId, string tenantId, CancellationToken cancel = default);

    /// <summary>
    /// The tenant of each non-terminal key that holds the scope and is not this consumer's own.
    /// Cross-tenant on purpose: scope names are global.
    /// </summary>
    Task<IReadOnlyList<string>> ListTenantsOfOtherHoldersAsync(
        string scope, string tenantId, string consumerId, CancellationToken cancel = default);

    /// <summary>Across tenants and every status.</summary>
    Task<bool> ExistsThumbprintAsync(
        string tenantId, string publicKeyThumbprint, CancellationToken cancel = default);

    /// <summary>The tenant of each non-terminal bearer key holding the scope, across tenants.</summary>
    Task<IReadOnlyList<string>> ListTenantsOfBearerHoldersAsync(string scope, CancellationToken cancel = default);

    Task<int> CountActiveAsync(string consumerId, string environment, string tenantId, CancellationToken cancel = default);
    Task<bool> ExistsNameAsync(string name, string consumerId, string environment, string tenantId, CancellationToken cancel = default);
    Task<bool> ExistsRotatingAsync(string consumerId, string environment, string tenantId, CancellationToken cancel = default);
    Task<ApiKey?> GetByIdAsync(Guid keyId, string tenantId, CancellationToken cancel = default);
    Task UpdateAsync(ApiKey apiKey, CancellationToken cancel = default);
    Task<IReadOnlyList<ApiKey>> GetNonTerminalByPrefixAsync(string keyPrefix, CancellationToken cancel = default);

    // 含終態金鑰：洩漏的字串可能屬於已撤銷的那一把，歧義判定不能只看還活著的。
    Task<IReadOnlyList<string>> GetTenantIdsByPrefixAsync(string keyPrefix, CancellationToken cancel = default);

    // System Agent scan (C9 CompleteGracePeriod) — cross-tenant on purpose: the grace-period
    // sweep is a system-wide job, not a per-tenant request, so unlike GetByIdAsync there is no
    // tenantId filter here.
    Task<IReadOnlyList<ApiKey>> GetRotatingAsync(CancellationToken cancel = default);

    // System Agent scan (C8 ExpireKey) — cross-tenant on purpose, same reasoning as
    // GetRotatingAsync above. Filters both the date predicate and terminal states here (rather
    // than in a per-key guard) — see ExpireKeyScanHandler's class comment for why this BC has no
    // per-key command handler this round.
    Task<IReadOnlyList<ApiKey>> GetExpiredNonTerminalAsync(DateTimeOffset now, CancellationToken cancel = default);

    // Data Plane validation hot path (ValidateKeyHandler) — cross-tenant on purpose, same
    // reasoning as GetRotatingAsync above: the validate-key request carries no tenantId
    // (api-spec.md §4.1 請求欄位表). ADR-017 Rule 6(a)'s unique index on KeyHash makes this an
    // O(1) equality lookup; the caller still re-checks the match with
    // CryptographicOperations.FixedTimeEquals (Rule 6(b)) after retrieval.
    Task<ApiKey?> GetByKeyHashAsync(string keyHash, CancellationToken cancel = default);

    /// <summary>Untracked and cross-tenant: a signed request names its key by id and nothing else.</summary>
    Task<ApiKey?> FindForValidationAsync(Guid keyId, CancellationToken cancel = default);
}
