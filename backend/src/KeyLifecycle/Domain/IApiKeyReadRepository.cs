using ApiKeyManagement.SharedKernel.Application;

namespace ApiKeyManagement.KeyLifecycle.Domain;

public sealed record ApiKeyWithUsage(ApiKey Key, DateTimeOffset? LastUsedAt);

/// <param name="ConsumerId">Null searches every consumer of the tenant.</param>
/// <param name="Name">Case-insensitive substring of the name.</param>
/// <param name="UnusedSince">Last used before this; a key never used counts from its creation.</param>
public sealed record KeyListFilter(
    string TenantId, string? ConsumerId, string? Environment, ApiKeyStatus? Status,
    string? Name = null, DateTimeOffset? ExpiresBefore = null,
    DateTimeOffset? UnusedSince = null, CredentialType? CredentialType = null);

public sealed record TenantKeyCount(string TenantId, int Keys);

/// <summary>Untracked reads for the query endpoints.</summary>
public interface IApiKeyReadRepository
{
    Task<ApiKeyWithUsage?> GetWithUsageAsync(Guid keyId, string tenantId, CancellationToken cancel = default);

    Task<PageSlice<ApiKeyWithUsage>> ListAsync(
        KeyListFilter filter, PageRequest<Guid> page, CancellationToken cancel = default);

    /// <summary>
    /// Per tenant, the bearer keys that still work (not revoked or expired) but were not hashed with
    /// <paramref name="pepperVersion"/>.
    /// </summary>
    Task<IReadOnlyList<TenantKeyCount>> CountUsableKeysOnOtherPeppersAsync(
        string pepperVersion, DateTimeOffset now, CancellationToken cancel = default);
}
