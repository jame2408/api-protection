using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using ApiKeyManagement.KeyLifecycle.Domain;

namespace ApiKeyManagement.KeyLifecycle.RotateKey;

// Nested oldKey/newKey shape per api-spec.md §3.2.4 response example.
public record RotateKeyResponse(
    RotateKeyResponse.OldKeyInfo OldKey,
    RotateKeyResponse.NewKeyInfo NewKey)
{
    public record OldKeyInfo(
        Guid KeyId,
        ApiKeyStatus LifecycleStatus,
        [property: Description("舊金鑰在這個時間之後失效")]
        DateTimeOffset GraceDeadline,
        Guid SuccessorKeyId
    );

    public record NewKeyInfo(
        Guid KeyId,
        string Name,
        string? KeyPrefix,
        string? TruncatedKey,
        [property: AllowedValues("Sandbox", "Production")]
        string Environment,
        IReadOnlyList<string> Scopes,
        ApiKeyStatus LifecycleStatus,
        Guid PolicyId,
        DateTimeOffset CreatedAt,
        DateTimeOffset ExpiresAt,
        Guid PredecessorKeyId,
        // Display-safe once — rawKey never appears in any other response (api-spec.md §3.2.4).
        [property: Description("完整金鑰，只在這次回應出現一次；Signature 金鑰沒有這個欄位")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RawKey,
        CredentialType CredentialType,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PublicKeyThumbprint = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Algorithm = null
    );
}
