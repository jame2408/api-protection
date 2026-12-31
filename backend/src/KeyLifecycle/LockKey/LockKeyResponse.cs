using ApiKeyManagement.KeyLifecycle.Domain;

namespace ApiKeyManagement.KeyLifecycle.LockKey;

// api-spec.md §3.2.10 的回應 — no lifecycleStatus field, unlike
// other endpoints' responses; shape is deliberately different.
public record LockKeyResponse(
    Guid KeyId,
    ApiKeyStatus PreviousStatus,
    DateTimeOffset LockedAt
);
