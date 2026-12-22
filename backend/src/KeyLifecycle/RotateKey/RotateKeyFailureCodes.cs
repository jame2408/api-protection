namespace ApiKeyManagement.KeyLifecycle.RotateKey;

public static class RotateKeyFailureCodes
{
    // Wire values are the shared generic codes (api-spec.md §2.2 / §3.2.4 Errors table) — reuse
    // the same literals as RevokeKeyFailureCodes.KeyNotFound / SuspendKeyFailureCodes
    // .InvalidStateTransition; SharedWeb declares them, so this BC does not register them.
    public const string KeyNotFound = "NOT_FOUND";
    public const string InvalidStateTransition = "INVALID_STATE_TRANSITION";

    // Consumer（限自身金鑰）ownership guard (api-spec.md §3.2.4 Errors 表), red-driven by
    // "Consumer 輪替非自身金鑰 — 拒絕". Same wire literal as ApiProblem.ForbiddenCode — reuse,
    // "FORBIDDEN" is declared in SharedWeb (mirrors ResumeKeyFailureCodes' reuse pattern).
    public const string Forbidden = "FORBIDDEN";

    // INV-4 guard (RotateKeyHandler, status guard 之後) — api-spec.md §3.2.4 Errors 表既有列，
    // rotate 首個專屬碼（非共用字面值，FailureStatusMap 首度註冊）。
    public const string RotationInProgress = "ROTATION_IN_PROGRESS";

    // Expired guard (RotateKeyHandler, status guard 之後、INV-4 guard 之前，detailed-design §6.2
    // guard order) — api-spec.md §3.2.4 Errors 表既有列，rotate 第二個專屬碼
    // （FailureStatusMap 註冊 409）。
    public const string KeyAlreadyExpired = "KEY_ALREADY_EXPIRED";
    public const string ValidationErrorGracePeriodInvalid = "VALIDATION_ERROR:grace_period_invalid";
}
