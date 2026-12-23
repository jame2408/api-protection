using ApiKeyManagement.KeyLifecycle.Domain;

namespace ApiKeyManagement.KeyLifecycle.CreateApiKey;

public static class CreateApiKeyFailureCodes
{
    public const string KeyLimitExceeded = "KEY_LIMIT_EXCEEDED";
    public const string KeyNameDuplicate = "KEY_NAME_DUPLICATE";
    public const string ScopeNotFound = "SCOPE_NOT_FOUND";
    public const string ExpiresAtExceedsMax = ApiKeyFailureCodes.ExpiresAtExceedsMax;
    public const string ValidationErrorNameInvalid = "VALIDATION_ERROR:name_invalid";
    public const string ValidationErrorEnvironmentInvalid = "VALIDATION_ERROR:environment_invalid";
    public const string ValidationErrorScopesEmpty = ApiKeyFailureCodes.ValidationErrorScopesEmpty;
    public const string ValidationErrorExpiresAtPast = ApiKeyFailureCodes.ValidationErrorExpiresAtPast;
    public const string ValidationErrorPrefix = "VALIDATION_ERROR";
}
