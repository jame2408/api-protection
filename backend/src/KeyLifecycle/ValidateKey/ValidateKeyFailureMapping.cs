namespace ApiKeyManagement.KeyLifecycle.ValidateKey;

/// <summary>
/// errorCode → httpStatusHint for validate-key's flat failure wire shape (api-spec.md §4.1). Not the same concept as <c>FailureStatusMap</c>: that one resolves an
/// RFC 9457 envelope (HTTP transport status + title) for this BC's other endpoints;
/// this one resolves a bare int carried *inside* a 200 OK body (2026-07-26 裁決, decision 1 —
/// validate-key is an internal RPC, the transport status is always 200, and Gateway alone
/// decides what to return to its own caller using this hint). Two failure wire shapes
/// coexisting in one BC is intentional, not duplication to collapse.
/// </summary>
public static class ValidateKeyFailureMapping
{
    // ValidateKeyFailureCodes 的每一個碼都要在此有一列。漏加時查找會拋出，由
    // UnhandledExceptionMiddleware 轉成通用 500。
    private static readonly Dictionary<string, int> HttpStatusHints = new()
    {
        [ValidateKeyFailureCodes.KeyNotFound] = 401,
        [ValidateKeyFailureCodes.KeyFormatInvalid] = 401,
        [ValidateKeyFailureCodes.KeyInactive] = 401,
        [ValidateKeyFailureCodes.KeyExpired] = 401,
        [ValidateKeyFailureCodes.KeyRevoked] = 401,
        [ValidateKeyFailureCodes.IpNotAllowed] = 403,
        [ValidateKeyFailureCodes.ScopeInsufficient] = 403,
        [ValidateKeyFailureCodes.SignatureRequired] = 401,
        [ValidateKeyFailureCodes.SignatureInvalid] = 401,
        [ValidateKeyFailureCodes.SignatureReplayed] = 401,
        [ValidateKeyFailureCodes.ContentDigestMismatch] = 401,
        [ValidateKeyFailureCodes.TenantSuspended] = 403,
        [ValidateKeyFailureCodes.EnvironmentMismatch] = 403,
    };

    public static int Resolve(string code) => HttpStatusHints[code];

    /// <summary>Every verdict and its hint, for the API document.</summary>
    public static IReadOnlyDictionary<string, int> All => HttpStatusHints;
}
