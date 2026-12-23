namespace ApiKeyManagement.KeyLifecycle.LockKey;

public static class LockKeyFailureCodes
{
    // Wire values are the shared generic codes (api-spec.md §2.2) — same literals as
    // RevokeKeyFailureCodes.KeyNotFound / SuspendKeyFailureCodes.InvalidStateTransition /
    // ResumeKeyFailureCodes.KeyNotFound / ResumeKeyFailureCodes.InvalidStateTransition.
    // SharedWeb's FailureStatusRegistry already declares these two codes; do NOT register them
    // again in this BC's FailureStatusMap (ADR-031 §2).
    public const string KeyNotFound = "NOT_FOUND";
    public const string InvalidStateTransition = "INVALID_STATE_TRANSITION";

    // Rotating 的舊金鑰在寬限期內仍可用，不能併入「已無事可做」的狀態衝突。
    public const string KeyRotating = "KEY_ROTATING";
    public const string ValidationErrorRequiredField = "VALIDATION_ERROR:required_field_missing";
    public const string ValidationErrorRuleIdTooLong = "VALIDATION_ERROR:rule_id_too_long";
    public const string ValidationErrorReasonTooLong = "VALIDATION_ERROR:reason_too_long";
    public const string ValidationErrorEvidenceTooLarge = "VALIDATION_ERROR:evidence_too_large";
}
