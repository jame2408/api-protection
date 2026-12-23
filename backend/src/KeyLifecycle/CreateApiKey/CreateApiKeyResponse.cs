using System.Text.Json.Serialization;
using ApiKeyManagement.KeyLifecycle.Domain;

namespace ApiKeyManagement.KeyLifecycle.CreateApiKey;

public record CreateApiKeyResponse(
    Guid KeyId,
    string ConsumerId,
    string TenantId,
    string Name,
    string? KeyPrefix,
    string? TruncatedKey,
    // 簽章金鑰沒有 rawKey：整個欄位省略，不是 null。
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RawKey,
    string Environment,
    IReadOnlyList<string> Scopes,
    ApiKeyStatus LifecycleStatus,
    Guid PolicyId,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    CredentialType CredentialType,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PublicKeyThumbprint = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Algorithm = null
);
