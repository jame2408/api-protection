namespace ApiKeyManagement.KeyLifecycle.Domain;

/// <summary>Codes of the rules the aggregate owns.</summary>
public static class ApiKeyFailureCodes
{
    public const string AgentSandboxOnly = "AGENT_SANDBOX_ONLY";
    public const string AgentSignatureKeyOnly = "AGENT_SIGNATURE_KEY_ONLY";
    public const string ValidationErrorPublicKeyUnexpected = "VALIDATION_ERROR:public_key_unexpected";
    public const string PublicKeyAlreadyRegistered = "PUBLIC_KEY_ALREADY_REGISTERED";
    public const string SignatureRequiredByScope = "SIGNATURE_REQUIRED_BY_SCOPE";
    public const string ValidationErrorPublicKeyInvalid = "VALIDATION_ERROR:public_key_invalid";
    public const string ExpiresAtExceedsMax = "EXPIRES_AT_EXCEEDS_MAX";
    public const string ValidationErrorScopesEmpty = "VALIDATION_ERROR:scopes_empty";
    public const string ValidationErrorScopesTooMany = "VALIDATION_ERROR:scopes_too_many";
    public const string ValidationErrorExpiresAtPast = "VALIDATION_ERROR:expires_at_past";
}
