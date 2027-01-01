using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.KeyLifecycle.ValidateKey;

// api-spec.md §4.1. `keyHash` never appears here — ADR-029 §3 / Implementation
// Rule 3.
public record ValidateKeyResponse(
    bool Valid,
    Guid KeyId,
    string TenantId,
    string ConsumerId,
    [property: AllowedValues("Sandbox", "Production")]
    string Environment,
    IReadOnlyList<string> Scopes,
    RateLimitSettings RateLimitConfig,
    // 簽章請求的 nonce 只能用一次，Gateway 不得快取結果（ADR-037 §7）。
    bool Cacheable
);
