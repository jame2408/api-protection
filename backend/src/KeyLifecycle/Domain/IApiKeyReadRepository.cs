namespace ApiKeyManagement.KeyLifecycle.Domain;

public sealed record ApiKeyWithUsage(ApiKey Key, DateTimeOffset? LastUsedAt);

public sealed record KeyListFilter(
    string TenantId, string ConsumerId, string? Environment, ApiKeyStatus? Status);

/// <summary>Untracked reads for the query endpoints.</summary>
public interface IApiKeyReadRepository
{
    Task<IReadOnlyList<ApiKeyWithUsage>> ListByConsumerAsync(
        KeyListFilter filter, CancellationToken cancel = default);
}
