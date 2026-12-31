namespace ApiKeyManagement.KeyLifecycle.CompleteGracePeriod;

public static class CompleteGracePeriodFailureCodes
{
    // Wire values are the shared generic codes (api-spec.md §2.2) — reuse the same literals as
    // RotateKeyFailureCodes.KeyNotFound / .InvalidStateTransition. This slice has no HTTP
    // endpoint (a background job runs it), so there is
    // no FailureStatusMap entry to register — these codes only ever surface via the
    // Result<T, Failure> returned to the (future) per-key command caller.
    public const string KeyNotFound = "NOT_FOUND";
    public const string InvalidStateTransition = "INVALID_STATE_TRANSITION";

    // "寬限期尚未到期 — 不處理" scenario's guard failure. Same no-wire-consumer situation as the
    // two codes above (no FailureStatusMap entry needed) — the scan handler (
    // CompleteGracePeriodScanHandler) only counts successes, it discards this Failure silently.
    public const string GracePeriodNotReached = "GRACE_PERIOD_NOT_REACHED";
}
