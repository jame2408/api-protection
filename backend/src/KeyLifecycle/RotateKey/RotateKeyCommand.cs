namespace ApiKeyManagement.KeyLifecycle.RotateKey;

public record RotateKeyCommand(
    string TenantId,
    Guid KeyId,
    TimeSpan? GracePeriod,
    // api-spec.md §3.2.4: Consumer（限自身金鑰）. Null for every other role —
    // only Consumer is held to the "own key" restriction (RotateKeyHandler guard).
    string? ActorConsumerId,
    // 未給則沿用原金鑰的授權。
    Guid? GrantId = null,
    string? PublicKey = null,
    // 代替使用者操作的是 AI 代理人（ADR-062 §3）。
    bool ByAgent = false
);
