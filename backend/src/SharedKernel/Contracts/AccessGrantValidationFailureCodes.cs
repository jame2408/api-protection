namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>The only grant failure codes (ADR-027 §3).</summary>
public static class AccessGrantValidationFailureCodes
{
    public const string GrantNotFound = "GRANT_NOT_FOUND";
    public const string GrantNotActive = "GRANT_NOT_ACTIVE";
    public const string ScopeNotGranted = "SCOPE_NOT_GRANTED";
}
