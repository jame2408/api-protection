using ApiKeyManagement.SharedKernel.Application;

namespace ApiKeyManagement.KeyLifecycle.Domain;

public sealed record ApiKeyWithUsage(ApiKey Key, DateTimeOffset? LastUsedAt);

public sealed record KeyListFilter(
    string TenantId, string ConsumerId, string? Environment, ApiKeyStatus? Status);

/// <summary>Untracked reads for the query endpoints.</summary>
public interface IApiKeyReadRepository
{
    Task<ApiKeyWithUsage?> GetWithUsageAsync(Guid keyId, string tenantId, CancellationToken cancel = default);

    Task<PageSlice<ApiKeyWithUsage>> ListByConsumerAsync(
        KeyListFilter filter, PageRequest<Guid> page, CancellationToken cancel = default);
}
