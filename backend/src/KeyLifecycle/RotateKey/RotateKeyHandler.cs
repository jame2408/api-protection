using ApiKeyManagement.KeyLifecycle.CreateApiKey;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Scopes;
using ApiKeyManagement.KeyLifecycle.Signatures;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.RotateKey;

public class RotateKeyHandler(
    IConsumerValidator consumerValidator,
    IApiKeyRepository keyRepository,
    IScopeRegistry scopeRegistry,
    KeyGrantGuard grantGuard,
    CredentialRequirement credentialRequirement,
    IAccessPolicyService accessPolicyService,
    IPlatformSettingsReader settingsReader,
    IApiKeyHasher keyHasher,
    TimeProvider clock
) : IRotateKeyHandler
{
    // api-spec.md §3.2.4: "未提供則使用系統預設值（24 小時）" (2026-07-12 使用者裁決).
    private static readonly TimeSpan DefaultGracePeriod = TimeSpan.FromHours(24);

    public async Task<Result<RotateKeyResponse, Failure>> HandleAsync(
        RotateKeyCommand command, CancellationToken cancel = default)
    {
        // 1. Guard: key exists (tenantId + keyId)
        var keyA = await keyRepository.GetByIdAsync(command.KeyId, command.TenantId, cancel);
        if (keyA is null)
            return FailureProvider.CreateFailure(RotateKeyFailureCodes.KeyNotFound);

        // 2. Guard: ownership (api-spec.md §3.2.4: Consumer（限自身金鑰）).
        //    Authorization logically precedes state validation, but needs keyA.ConsumerId, so it
        //    lands here — right after the exists guard, before status. ActorConsumerId is null
        //    for every role but Consumer (decided by role, not by claim presence), so only Consumers
        //    are held to the "own key" restriction — role policy (RequireRole) already narrowed
        //    the endpoint to TenantAdmin/Consumer upstream (RotateKeyEndpoint.cs).
        if (command.ActorConsumerId is not null && command.ActorConsumerId != keyA.ConsumerId)
            return FailureProvider.CreateFailure(RotateKeyFailureCodes.Forbidden);

        // 輪替沿用原金鑰的憑證類型，所以看它就知道會不會發出 Bearer。
        if (ApiKey.RefusedToAgent(command.ByAgent, keyA.Environment, keyA.CredentialType) is { } refused)
            return refused;

        // 新金鑰等同建立：租戶要啟用中、consumer 要存在（I1）。
        var validation = await consumerValidator.ValidateAsync(command.TenantId, keyA.ConsumerId, cancel);
        if (!validation.IsValid)
            return FailureProvider.CreateFailure(validation.ErrorCode!);

        // 上限是平台設定，只在新的輪替套用；已在寬限期內的金鑰不受影響。
        if (command.GracePeriod is { } grace
            && (grace <= TimeSpan.Zero
                || grace > TimeSpan.FromDays((await settingsReader.ReadAsync(cancel)).MaxGracePeriodDays)))
        {
            return FailureProvider.CreateFailure(RotateKeyFailureCodes.ValidationErrorGracePeriodInvalid);
        }

        // 3. Guard: status = Active
        if (keyA.Status != ApiKeyStatus.Active)
            return FailureProvider.CreateFailure(RotateKeyFailureCodes.InvalidStateTransition);

        // now is read once here (not just before InitiateRotation) so the expired guard below and
        // the eventual InitiateRotation call share the same instant — avoids two clock reads per
        // request.
        var now = clock.GetUtcNow();

        // 4. Guard: 尚未到期 (KEY_ALREADY_EXPIRED) — guard order: status →
        //    尚未到期 → 無其他 Rotating (below).
        if (keyA.ExpiresAt <= now)
            return FailureProvider.CreateFailure(RotateKeyFailureCodes.KeyAlreadyExpired);

        // 5 之後的「先查後寫」和建立金鑰共用同一把鎖（ADR-033 §3），否則兩把金鑰能同時通過 INV-4。
        return await keyRepository.InConsumerScopeAsync(
            command.TenantId, keyA.ConsumerId, keyA.Environment,
            () => RotateSerializedAsync(keyA, command, now, cancel),
            cancel);
    }

    private async Task<Result<RotateKeyResponse, Failure>> RotateSerializedAsync(
        ApiKey keyA, RotateKeyCommand command, DateTimeOffset now, CancellationToken cancel)
    {
        // 5. Guard: no other Rotating key in the same Consumer + Environment scope
        //    (api-spec.md §3.2.4 ROTATION_IN_PROGRESS).
        //    Zero-I/O guards (exists/ownership/status/expired) run first; this is the
        //    first I/O guard after them.
        if (await keyRepository.ExistsRotatingAsync(keyA.ConsumerId, keyA.Environment, command.TenantId, cancel))
            return FailureProvider.CreateFailure(RotateKeyFailureCodes.RotationInProgress);

        // 停用的 scope 不發給新金鑰，輪替也算。
        if (await scopeRegistry.AnyDisabledAsync(keyA.Scopes, cancel))
            return FailureProvider.CreateFailure(CreateApiKeyFailureCodes.ScopeNotFound);

        // 新金鑰依當下的 scope 歸屬與授權檢查（ADR-035 §3）。
        var grant = await grantGuard.CheckAsync(
            command.GrantId ?? keyA.GrantId, command.TenantId, keyA.ConsumerId, keyA.Scopes, cancel);
        if (grant.IsFailure)
            return grant.Error;

        // 憑證類型沿用原金鑰；簽章金鑰要換一把沒登記過的公鑰（ADR-037 §1）。
        var credential = await credentialRequirement.ResolveAsync(
            keyA.TenantId, keyA.CredentialType, command.PublicKey, keyA.Scopes, cancel);
        if (credential.IsFailure)
            return credential.Error;

        // 6. Create AccessPolicy (I2) for Key B — same allowlist and rate limit as Key A, committed
        //    with Key B (same DI scope / DbContext = same transaction).
        var keyBId = Guid.NewGuid();
        var policy = await accessPolicyService.CopyPolicyAsync(keyA.Id, keyBId, command.TenantId, cancel);
        if (policy.ErrorCode is not null)
            return FailureProvider.CreateFailure(policy.ErrorCode);

        // 7. Create Key B — inherits name/scopes/environment/expiresAt from Key A (rotation only
        //    replaces credential material, not the validity window — 2026-07-12 使用者裁決).
        ApiKey keyB;
        string? rawKey = null;
        if (credential.Value.Type == CredentialType.Signature)
        {
            keyB = ApiKey.CreateSigned(
                keyA.ConsumerId,
                command.TenantId,
                keyA.Name,
                keyA.Environment,
                keyA.Scopes,
                keyA.ExpiresAt,
                policy.PolicyId!.Value,
                credential.Value.Spki!,
                credential.Value.Thumbprint!,
                keyBId,
                grant.Value);
        }
        else
        {
            (keyB, rawKey) = ApiKey.Create(
                keyA.ConsumerId,
                command.TenantId,
                keyA.Name,
                keyA.Environment,
                keyA.Scopes,
                keyA.ExpiresAt,
                policy.PolicyId!.Value,
                keyHasher,
                keyBId,
                grant.Value);
        }

        // 8. Transition Key A → Rotating + link successor; link Key B's predecessor.
        keyA.InitiateRotation(keyB.Id, command.GracePeriod ?? DefaultGracePeriod, now);
        keyB.SetPredecessor(keyA.Id);

        // 9. 一次提交：SaveAsync 同時寫入 key B、policy，以及 tracked 的 key A 變更。
        await keyRepository.SaveAsync(keyB, cancel);

        return new RotateKeyResponse(
            OldKey: new RotateKeyResponse.OldKeyInfo(
                KeyId: keyA.Id,
                LifecycleStatus: keyA.Status,
                GraceDeadline: keyA.GraceDeadline!.Value,
                SuccessorKeyId: keyA.SuccessorKeyId!.Value),
            NewKey: new RotateKeyResponse.NewKeyInfo(
                KeyId: keyB.Id,
                Name: keyB.Name,
                KeyPrefix: keyB.KeyPrefix,
                // Display-safe suffix for identifying the key after rawKey is shown once (api-spec.md §2.2).
                TruncatedKey: rawKey is null ? null : "..." + rawKey[^4..],
                Environment: keyB.Environment,
                Scopes: keyB.Scopes,
                LifecycleStatus: keyB.Status,
                PolicyId: keyB.PolicyId,
                CreatedAt: keyB.CreatedAt,
                ExpiresAt: keyB.ExpiresAt,
                PredecessorKeyId: keyB.PredecessorKeyId!.Value,
                RawKey: rawKey,
                CredentialType: keyB.CredentialType,
                PublicKeyThumbprint: keyB.PublicKeyThumbprint,
                Algorithm: keyB.CredentialType == CredentialType.Signature ? SignaturePublicKey.Algorithm : null));
    }
}
