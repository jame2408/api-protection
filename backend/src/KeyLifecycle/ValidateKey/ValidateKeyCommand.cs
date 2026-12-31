using ApiKeyManagement.KeyLifecycle.Signatures;

namespace ApiKeyManagement.KeyLifecycle.ValidateKey;

// api-spec.md §4.1 請求欄位表：no tenantId — the hash lookup is cross-tenant by design
// (ValidateKeyHandler class comment), tenantId comes back out in the response instead.
public record ValidateKeyCommand(
    string? ApiKey,
    string SourceIp,
    string RequestedScope,
    // Gateway 服務的環境，必須與金鑰的環境相同（ADR-058）。
    string Environment,
    string? RequestId,
    // 與 ApiKey 二擇一。
    SignedRequestFacts? Signature = null
);
