using ApiKeyManagement.KeyLifecycle.Domain;

namespace ApiKeyManagement.KeyLifecycle;

/// <summary>One row of the key list (api-spec.md §3.2.2). Never carries the hash or the raw key.</summary>
public record KeySummaryView(
    Guid KeyId,
    string Name,
    string KeyPrefix,
    string? TruncatedKey,
    string Environment,
    IReadOnlyList<string> Scopes,
    ApiKeyStatus LifecycleStatus,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LastUsedAt)
{
    public static KeySummaryView From(ApiKeyWithUsage row) => new(
        row.Key.Id,
        row.Key.Name,
        row.Key.KeyPrefix,
        Truncate(row.Key),
        row.Key.Environment,
        row.Key.Scopes,
        row.Key.Status,
        row.Key.CreatedAt,
        row.Key.ExpiresAt,
        row.LastUsedAt);

    internal static string? Truncate(ApiKey key) => key.KeyLastFour is null ? null : "..." + key.KeyLastFour;
}
