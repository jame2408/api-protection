namespace ApiKeyManagement.KeyLifecycle.SuspendKey;

public static class SuspendKeyFailureCodes
{
    // Wire value is the shared generic code (api-spec.md §2.2) — reuses the same literal as
    // RevokeKeyFailureCodes.KeyNotFound; FailureStatusMap must not register this key twice.
    public const string KeyNotFound = "NOT_FOUND";
    public const string InvalidStateTransition = "INVALID_STATE_TRANSITION";
    public const string ValidationErrorReasonEmpty = "VALIDATION_ERROR:reason_empty";
    public const string ValidationErrorReasonTooLong = "VALIDATION_ERROR:reason_too_long";
    public const string ValidationErrorPrefix = "VALIDATION_ERROR";
    public const string HumanActorRequired = "HUMAN_ACTOR_REQUIRED";
}
