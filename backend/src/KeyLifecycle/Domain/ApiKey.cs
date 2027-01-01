using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ApiKeyManagement.KeyLifecycle.Domain.Events;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.KeyLifecycle.Domain;

public class ApiKey : AggregateRoot<Guid>
{
    private const int MaxActiveKeysPerConsumerEnv = 10;
    private const int MaxKeyValidityDays = 365;
    private const int MaxScopes = 100;
    // 洩漏通報只靠前綴時，租戶段要長到不會和別的租戶撞在一起。
    private const int TenantSegmentLength = 12;

    public const string LeakedInPublicRepositoryReason = "Key leaked in public repository";

    public string ConsumerId { get; private set; } = string.Empty;
    public string TenantId { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Environment { get; private set; } = string.Empty;
    public IReadOnlyList<string> Scopes { get; private set; } = [];
    public ApiKeyStatus Status { get; private set; }

    /// <summary>
    /// The current suspension was imposed by SecurityAdmin or PlatformAdmin, so the tenant cannot
    /// lift it. False whenever the key is not suspended.
    /// </summary>
    public bool SuspendedBySecurity { get; private set; }
    public CredentialType CredentialType { get; private set; }

    /// <summary>Null on signature keys, which have no bearer secret.</summary>
    public string? KeyPrefix { get; private set; }

    /// <summary>Null on signature keys.</summary>
    public string? KeyHash { get; private set; }

    /// <summary>
    /// Which pepper <see cref="KeyHash"/> was computed with. Null on signature keys and on keys created
    /// before it was stored.
    /// </summary>
    public string? PepperVersion { get; private set; }

    /// <summary>DER SubjectPublicKeyInfo of a signature key; the private key never reaches the system.</summary>
    public byte[]? PublicKeySpki { get; private set; }

    public string? PublicKeyThumbprint { get; private set; }

    /// <summary>
    /// Last four characters of the raw key (part of its checksum), for display only. Null on keys
    /// created before it was stored.
    /// </summary>
    public string? KeyLastFour { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public Guid PolicyId { get; private set; }

    /// <summary>The access grant the key was issued under; null when it needed none.</summary>
    public Guid? GrantId { get; private set; }
    public Guid? SuccessorKeyId { get; private set; }
    public Guid? PredecessorKeyId { get; private set; }
    public DateTimeOffset? GraceDeadline { get; private set; }

    /// <summary>
    /// The ruleId that triggered the most recent <see cref="Lock"/>, persisted so
    /// <see cref="Expire"/> can build a reason string when a Locked key later expires.
    /// Previously only carried on the KeyLocked event — this field closes that persistence gap.
    /// </summary>
    public string? LockRuleId { get; private set; }

    // EF Core
    private ApiKey() { }

    public static int GetMaxActiveKeys() => MaxActiveKeysPerConsumerEnv;
    public static int GetMaxValidityDays() => MaxKeyValidityDays;

    /// <summary>ADR-017 Rule 6(b): the stored hash is compared in constant time, never with ==.</summary>
    public bool MatchesHash(string computedHash) =>
        KeyHash is not null && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(KeyHash), Encoding.UTF8.GetBytes(computedHash));

    /// <summary>A key grants at least one scope, and no more than the cap.</summary>
    public static Result<string[], Failure> RequireScopes(IReadOnlyList<string>? scopes)
    {
        if (scopes is not { Count: > 0 })
            return FailureProvider.CreateFailure(ApiKeyFailureCodes.ValidationErrorScopesEmpty);
        if (scopes.Count > MaxScopes)
            return FailureProvider.CreateFailure(ApiKeyFailureCodes.ValidationErrorScopesTooMany);

        return scopes.ToArray();
    }

    /// <summary>
    /// What an AI agent may change: <c>Sandbox</c> keys, and it issues no <c>Bearer</c> key, whose raw text
    /// would stay in its conversation (ADR-062 §3). Checked after the key is known to exist and to be the
    /// caller's, before anything about its state.
    /// </summary>
    /// <param name="issued">The credential type of a key the change creates; null when it creates none.</param>
    /// <returns>Null when the change is allowed.</returns>
    public static Failure? RefusedToAgent(bool byAgent, string environment, CredentialType? issued = null)
    {
        if (!byAgent)
            return null;
        if (environment != ApiKeyEnvironments.Sandbox)
            return FailureProvider.CreateFailure(ApiKeyFailureCodes.AgentSandboxOnly);

        return issued == Domain.CredentialType.Bearer
            ? FailureProvider.CreateFailure(ApiKeyFailureCodes.AgentSignatureKeyOnly)
            : null;
    }

    /// <summary>A new key expires in the future, within the maximum validity.</summary>
    /// <param name="maxValidityDays">The platform's maximum for the key's environment.</param>
    public static Result<DateTimeOffset, Failure> RequireValidExpiry(
        DateTimeOffset expiresAt, DateTimeOffset now, int maxValidityDays)
    {
        if (expiresAt <= now)
            return FailureProvider.CreateFailure(ApiKeyFailureCodes.ValidationErrorExpiresAtPast);
        if (expiresAt > now.AddDays(maxValidityDays))
            return FailureProvider.CreateFailure(ApiKeyFailureCodes.ExpiresAtExceedsMax);

        return expiresAt;
    }

    /// <summary>
    /// Creates a new bearer key. Returns the aggregate and the raw key (display once).
    /// </summary>
    public static (ApiKey key, string rawKey) Create(
        string consumerId,
        string tenantId,
        string name,
        string environment,
        IReadOnlyList<string> scopes,
        DateTimeOffset expiresAt,
        Guid policyId,
        IApiKeyHasher hasher,
        Guid? id = null,
        Guid? grantId = null)
    {
        var (prefix, rawKey, keyHash) = GenerateKeyMaterial(tenantId, environment, hasher);
        var key = New(consumerId, tenantId, name, environment, scopes, expiresAt, policyId, id, grantId);
        key.CredentialType = CredentialType.Bearer;
        key.KeyPrefix = prefix;
        key.KeyHash = keyHash;
        key.PepperVersion = hasher.PepperVersion;
        key.KeyLastFour = rawKey[^4..];
        key.RecordCreated();

        return (key, rawKey);
    }

    /// <summary>Creates a signature key: only the public half is ever known here (ADR-037 §1).</summary>
    public static ApiKey CreateSigned(
        string consumerId,
        string tenantId,
        string name,
        string environment,
        IReadOnlyList<string> scopes,
        DateTimeOffset expiresAt,
        Guid policyId,
        byte[] publicKeySpki,
        string publicKeyThumbprint,
        Guid? id = null,
        Guid? grantId = null)
    {
        var key = New(consumerId, tenantId, name, environment, scopes, expiresAt, policyId, id, grantId);
        key.CredentialType = CredentialType.Signature;
        key.PublicKeySpki = publicKeySpki;
        key.PublicKeyThumbprint = publicKeyThumbprint;
        key.RecordCreated();

        return key;
    }

    // 呼叫端要先建 AccessPolicy 時，需預先決定 keyId 讓兩者互相指向。
    private static ApiKey New(
        string consumerId, string tenantId, string name, string environment, IReadOnlyList<string> scopes,
        DateTimeOffset expiresAt, Guid policyId, Guid? id, Guid? grantId) => new()
        {
            Id = id ?? Guid.NewGuid(),
            ConsumerId = consumerId,
            TenantId = tenantId,
            Name = name,
            Environment = environment,
            Scopes = scopes,
            Status = ApiKeyStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = expiresAt,
            PolicyId = policyId,
            GrantId = grantId,
        };

    private void RecordCreated() => AddDomainEvent(new KeyCreated(
        EventId: Guid.NewGuid(),
        OccurredAt: CreatedAt,
        KeyId: Id,
        ConsumerId: ConsumerId,
        TenantId: TenantId,
        Name: Name,
        Environment: Environment,
        Scopes: Scopes,
        KeyPrefix: KeyPrefix,
        ExpiresAt: ExpiresAt,
        PolicyId: PolicyId,
        GrantId: GrantId,
        CredentialType: CredentialType.ToString(),
        PublicKeyThumbprint: PublicKeyThumbprint));

    /// <summary>
    /// Revokes the key. Captures the previous status for the KeyRevoked event; guards
    /// (not-found / empty reason / terminal state) are the handler's responsibility.
    /// </summary>
    public void Revoke(string reason, Actor revokedBy)
    {
        var previousStatus = Status;
        Status = ApiKeyStatus.Revoked;
        SuspendedBySecurity = false;
        SuccessorKeyId = null;

        AddDomainEvent(new KeyRevoked(
            EventId: Guid.NewGuid(),
            OccurredAt: DateTimeOffset.UtcNow,
            KeyId: Id,
            PreviousStatus: previousStatus.ToString(),
            Reason: reason,
            RevokedBy: revokedBy));
    }

    /// <summary>
    /// Rotating, or suspended in the middle of a rotation: only a rotating key keeps a successor
    /// while suspended, so the link is what remembers which state to go back to.
    /// </summary>
    public bool HasRotationInProgress =>
        Status == ApiKeyStatus.Rotating || (Status == ApiKeyStatus.Suspended && SuccessorKeyId is not null);

    /// <summary>
    /// A usable key can always be suspended. Security level may also take over a tenant's own
    /// suspension, otherwise a tenant admin could get ahead of it by suspending first.
    /// </summary>
    public bool CanSuspend(bool bySecurity) =>
        Status is ApiKeyStatus.Active or ApiKeyStatus.Rotating
        || (bySecurity && Status == ApiKeyStatus.Suspended && !SuspendedBySecurity);

    /// <summary>
    /// Suspends the key; a rotation in progress keeps its deadline. Guards (not-found / status) are
    /// the handler's responsibility; mirrors <see cref="Revoke"/>.
    /// </summary>
    public void Suspend(string reason, Actor suspendedBy, bool bySecurity)
    {
        var previousStatus = Status;
        Status = ApiKeyStatus.Suspended;
        SuspendedBySecurity = bySecurity;

        AddDomainEvent(new KeySuspended(
            EventId: Guid.NewGuid(),
            OccurredAt: DateTimeOffset.UtcNow,
            KeyId: Id,
            SuspendedBy: suspendedBy,
            Reason: reason,
            PreviousStatus: previousStatus.ToString(),
            BySecurity: bySecurity));
    }

    /// <summary>
    /// Locks the key following an automated anomaly-detection rule hit. Guards (not-found /
    /// non-Active status) are the handler's responsibility; mirrors <see cref="Suspend"/>.
    /// Persists <paramref name="ruleId"/> to <see cref="LockRuleId"/> so a later
    /// <see cref="Expire"/> can use it to build the Locked→Revoked reason.
    /// </summary>
    public void Lock(string ruleId, string reason, JsonElement evidence)
    {
        Status = ApiKeyStatus.Locked;
        LockRuleId = ruleId;

        AddDomainEvent(new KeyLocked(
            EventId: Guid.NewGuid(),
            OccurredAt: DateTimeOffset.UtcNow,
            KeyId: Id,
            RuleId: ruleId,
            Reason: reason,
            Evidence: evidence));
    }

    /// <summary>
    /// Resumes the key. Guards (not-found / non-Suspended status) are the handler's
    /// responsibility; mirrors <see cref="Suspend"/>. No actor-type restriction — invariant 6
    /// ("human-only") only constrains Suspend, not Resume.
    /// </summary>
    public void Resume(Actor resumedBy)
    {
        Status = SuccessorKeyId is null ? ApiKeyStatus.Active : ApiKeyStatus.Rotating;
        SuspendedBySecurity = false;

        AddDomainEvent(new KeyResumed(
            EventId: Guid.NewGuid(),
            OccurredAt: DateTimeOffset.UtcNow,
            KeyId: Id,
            ResumedBy: resumedBy,
            Status: Status.ToString()));
    }

    /// <summary>
    /// Unlocks the key. Guards (not-found / non-Locked status) are the handler's
    /// responsibility; mirrors <see cref="Resume"/>. Clears <see cref="LockRuleId"/> — unlocking
    /// ends the security context the rule established, so a stale ruleId must not be referenced
    /// if this key is later locked and expires again.
    /// </summary>
    public void Unlock(Actor unlockedBy)
    {
        Status = ApiKeyStatus.Active;
        LockRuleId = null;

        AddDomainEvent(new KeyUnlocked(
            EventId: Guid.NewGuid(),
            OccurredAt: DateTimeOffset.UtcNow,
            KeyId: Id,
            UnlockedBy: unlockedBy));
    }

    /// <summary>
    /// Clears the predecessor link on a rotation successor (used when a rotating predecessor is
    /// revoked, so that the successor stops pointing at it).
    /// </summary>
    public void ClearPredecessorLink() => PredecessorKeyId = null;

    /// <summary>
    /// Initiates rotation on this key (Key A). Deliberately merges the Active → Rotating
    /// transition with setting the successor link in one method: "a Rotating key always has a
    /// successor" is guaranteed by this method's signature — there is no
    /// code path that can leave the key in Rotating without a successor. Guards (not-found /
    /// non-Active) are the handler's responsibility; mirrors <see cref="Suspend"/>.
    /// </summary>
    public void InitiateRotation(Guid successorKeyId, TimeSpan gracePeriod, DateTimeOffset now)
    {
        Status = ApiKeyStatus.Rotating;
        SuccessorKeyId = successorKeyId;
        GraceDeadline = now + gracePeriod;

        AddDomainEvent(new KeyRotationInitiated(
            EventId: Guid.NewGuid(),
            OccurredAt: now,
            OldKeyId: Id,
            NewKeyId: successorKeyId,
            GraceDeadline: GraceDeadline.Value));
    }

    /// <summary>
    /// Sets the predecessor link on this key (Key B, the rotation successor). Mirrors
    /// <see cref="ClearPredecessorLink"/>'s single-line style.
    /// </summary>
    public void SetPredecessor(Guid predecessorKeyId) => PredecessorKeyId = predecessorKeyId;

    /// <summary>
    /// Completes the grace period on this key (Key A) once the scan determines
    /// now &gt;= GraceDeadline: transitions Rotating → Revoked and clears the successor link.
    /// SuccessorKeyId is captured before clearing — every Rotating key has a successor, so this
    /// method's caller (the Rotating-status guard already passed) never observes a null here. Guards
    /// (not-found / non-Rotating / deadline) are the handler's responsibility; mirrors
    /// <see cref="InitiateRotation"/>. GraceDeadline itself is left untouched — kept as a
    /// historical record.
    /// </summary>
    public void CompleteGracePeriod(DateTimeOffset now)
    {
        var successorKeyId = SuccessorKeyId!.Value;
        var previousStatus = Status;

        Status = ApiKeyStatus.Revoked;
        SuspendedBySecurity = false;
        SuccessorKeyId = null;

        AddDomainEvent(new KeyGracePeriodExpired(
            EventId: Guid.NewGuid(),
            OccurredAt: now,
            KeyId: Id,
            SuccessorKeyId: successorKeyId,
            PreviousStatus: previousStatus.ToString()));
    }

    /// <summary>
    /// Records that this key must be flagged to Security Admin and Consumer following a
    /// Secret Scanner leak detection (RevokeLeakedKeys slice) — separate from the KeyRevoked
    /// event so the revoke path itself stays reason-agnostic.
    /// </summary>
    public void NotifyLeakDetected() =>
        AddDomainEvent(new KeyLeakNotificationRequested(
            EventId: Guid.NewGuid(),
            OccurredAt: DateTimeOffset.UtcNow,
            KeyId: Id,
            Audiences: ["SecurityAdmin", "Consumer"],
            ConsumerId: ConsumerId));

    /// <summary>
    /// System actor used when this aggregate raises events on its own initiative rather than in
    /// response to a caller-supplied actor (expiry-scan branch of <see cref="Expire"/>).
    /// The reason string and the actor of a locked key's expiry are system constants, not a caller
    /// choice — so <see cref="Expire"/>'s signature stays unchanged and does not accept
    /// an actor parameter. Naming mirrors the secret-scanner actor in
    /// RevokeLeakedKeysEndpoint.cs.
    /// </summary>
    private static readonly Actor ExpiryScanActor = new(ActorType.System, "expiry-scan", "Expiry Scan");

    /// <summary>
    /// Expires this key once the scan determines now &gt;= ExpiresAt: captures the previous
    /// status and transitions to Expired. Guards (terminal-state / date) are the caller's
    /// (query-side) responsibility — see ExpireKeyScanHandler's class comment for why this BC
    /// filters at the repository query instead of a per-key guard; mirrors
    /// <see cref="CompleteGracePeriod"/>.
    ///
    /// Locked → Revoked branch (ADR-057 Decision §4): a locked key that
    /// expires is revoked instead of expired, to preserve the security context that caused the
    /// lock — the only asymmetric transition among C8's four scan branches. Delegates to
    /// <see cref="Revoke"/> rather than assigning fields directly: Revoke already encapsulates
    /// previousStatus capture, clearing SuccessorKeyId, and raising KeyRevoked — exactly the
    /// semantics T10 calls for; duplicating that here would create two Revoked-transition
    /// implementations. `LockRuleId ?? "unknown"` covers pre-migration Locked rows that predate
    /// this field: producing a readable reason beats an NRE or an empty parenthetical
    /// (a revocation must carry a reason).
    /// </summary>
    public void Expire(DateTimeOffset now)
    {
        if (Status == ApiKeyStatus.Locked)
        {
            Revoke($"System: locked key expired (original lock rule: {LockRuleId ?? "unknown"})", ExpiryScanActor);
            return;
        }

        var previousStatus = Status;
        Status = ApiKeyStatus.Expired;
        SuspendedBySecurity = false;

        AddDomainEvent(new KeyExpired(
            EventId: Guid.NewGuid(),
            OccurredAt: now,
            KeyId: Id,
            PreviousStatus: previousStatus.ToString()));
    }

    private static (string prefix, string rawKey, string keyHash) GenerateKeyMaterial(
        string tenantId, string environment, IApiKeyHasher hasher)
    {
        // prefix: apk_{first 12 alphanumerics of tenantId}_{envAbbr}
        var tenantAbbr = new string([.. tenantId.Where(char.IsAsciiLetterOrDigit).Take(TenantSegmentLength)])
            .ToLowerInvariant();
        var envAbbr = environment.ToLowerInvariant() switch
        {
            "production" => "prod",
            "sandbox" => "sbx",
            _ => environment.ToLowerInvariant()[..Math.Min(4, environment.Length)]
        };
        var prefix = $"{ApiKeyFormat.Prefix}{tenantAbbr}_{envAbbr}";

        // random body: 40 hex chars (160-bit; ADR-017 Implementation Rule 1 sets the floor).
        // 末四碼（校驗碼）會存下供顯示，等於公開 16 bits，留餘量後仍高於 128 bits。
        var randomBytes = RandomNumberGenerator.GetBytes(20);
        var randomHex = Convert.ToHexString(randomBytes).ToLowerInvariant();

        var combined = $"{prefix}_{randomHex}";
        var rawKey = $"{combined}_{ApiKeyFormat.ComputeChecksum(combined)}";

        // hash: HMAC-SHA256 + server-side pepper (ADR-017 Implementation Rule 3)
        var keyHash = hasher.ComputeHash(rawKey);

        return (prefix, rawKey, keyHash);
    }
}
