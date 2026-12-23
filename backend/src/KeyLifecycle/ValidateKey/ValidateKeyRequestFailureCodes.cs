namespace ApiKeyManagement.KeyLifecycle.ValidateKey;

/// <summary>
/// Rejections of the call itself. Kept apart from <see cref="ValidateKeyFailureCodes"/>, whose
/// members are all verdicts on a key and need an httpStatusHint.
/// </summary>
public static class ValidateKeyRequestFailureCodes
{
    public const string ValidationErrorRequiredField = "VALIDATION_ERROR:required_field_missing";
}
