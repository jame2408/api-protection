namespace ApiKeyManagement.KeyLifecycle.ValidateKey;

/// <summary>
/// Rejections of the call itself. Kept apart from <see cref="ValidateKeyFailureCodes"/>, whose
/// members are all verdicts on a key and need an httpStatusHint.
/// </summary>
public static class ValidateKeyRequestFailureCodes
{
    public const string ValidationErrorRequiredField = "VALIDATION_ERROR:required_field_missing";
    public const string ValidationErrorCredentialAmbiguous = "VALIDATION_ERROR:credential_ambiguous";
    public const string ValidationErrorBodyHashInvalid = "VALIDATION_ERROR:body_hash_invalid";
    public const string ValidationErrorQueryInvalid = "VALIDATION_ERROR:query_invalid";
    public const string ValidationErrorEnvironmentInvalid = "VALIDATION_ERROR:environment_invalid";
}
