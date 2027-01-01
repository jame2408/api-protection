using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Signatures;

namespace ApiKeyManagement.KeyLifecycle;

/// <summary>One row of the key list (api-spec.md §3.2.2). Never carries the hash or the raw key.</summary>
public record KeySummaryView(
    Guid KeyId,
    string Name,
    string? KeyPrefix,
    [property: Description("... 加金鑰末四碼，只供辨識")]
    string? TruncatedKey,
    [property: AllowedValues("Sandbox", "Production")]
    string Environment,
    IReadOnlyList<string> Scopes,
    ApiKeyStatus LifecycleStatus,
    [property: Description("true 表示資安層級下達的暫停，TenantAdmin 不能恢復")]
    bool SuspendedBySecurity,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LastUsedAt,
    Guid? GrantId,
    CredentialType CredentialType,
    string? Algorithm,
    string? PublicKeyThumbprint)
{
    public static KeySummaryView From(ApiKeyWithUsage row) => new(
        row.Key.Id,
        row.Key.Name,
        row.Key.KeyPrefix,
        Truncate(row.Key),
        row.Key.Environment,
        row.Key.Scopes,
        row.Key.Status,
        row.Key.SuspendedBySecurity,
        row.Key.CreatedAt,
        row.Key.ExpiresAt,
        row.LastUsedAt,
        row.Key.GrantId,
        row.Key.CredentialType,
        AlgorithmOf(row.Key),
        row.Key.PublicKeyThumbprint);

    internal static string? AlgorithmOf(ApiKey key)
        => key.CredentialType == CredentialType.Signature ? SignaturePublicKey.Algorithm : null;

    internal static string? Truncate(ApiKey key) => key.KeyLastFour is null ? null : "..." + key.KeyLastFour;
}

/// <summary>One row of the tenant-wide key search (api-spec.md §3.2.2a).</summary>
public sealed record TenantKeySummaryView : KeySummaryView
{
    private TenantKeySummaryView(KeySummaryView summary, string consumerId) : base(summary)
        => ConsumerId = consumerId;

    // 只有 getter 時，文件會把它當成可為 null。
    public string ConsumerId { get; private init; }

    public static new TenantKeySummaryView From(ApiKeyWithUsage row)
        => new(KeySummaryView.From(row), row.Key.ConsumerId);
}

/// <summary>Key detail (api-spec.md §3.2.3).</summary>
public record KeyDetailView(
    Guid KeyId,
    string ConsumerId,
    string TenantId,
    string Name,
    string? KeyPrefix,
    [property: Description("... 加金鑰末四碼，只供辨識")]
    string? TruncatedKey,
    [property: AllowedValues("Sandbox", "Production")]
    string Environment,
    IReadOnlyList<string> Scopes,
    ApiKeyStatus LifecycleStatus,
    [property: Description("true 表示資安層級下達的暫停，TenantAdmin 不能恢復")]
    bool SuspendedBySecurity,
    Guid PolicyId,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LastUsedAt,
    Guid? SuccessorKeyId,
    Guid? PredecessorKeyId,
    [property: Description("輪替中才有值：舊金鑰在這個時間之後失效")]
    DateTimeOffset? GraceDeadline,
    Guid? GrantId,
    CredentialType CredentialType,
    string? Algorithm,
    string? PublicKeyThumbprint)
{
    public static KeyDetailView From(ApiKeyWithUsage row)
    {
        var key = row.Key;

        return new KeyDetailView(
            key.Id, key.ConsumerId, key.TenantId, key.Name, key.KeyPrefix, KeySummaryView.Truncate(key),
            key.Environment, key.Scopes, key.Status, key.SuspendedBySecurity, key.PolicyId, key.CreatedAt, key.ExpiresAt, row.LastUsedAt,
            key.SuccessorKeyId, key.PredecessorKeyId,
            // 寬限期結束後欄位仍留在資料上作紀錄，對外只在輪替中有值。
            key.HasRotationInProgress ? key.GraceDeadline : null,
            key.GrantId, key.CredentialType, KeySummaryView.AlgorithmOf(key), key.PublicKeyThumbprint);
    }
}
