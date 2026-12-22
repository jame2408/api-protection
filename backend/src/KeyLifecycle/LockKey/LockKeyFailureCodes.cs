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
}
