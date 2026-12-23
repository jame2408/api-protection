namespace ApiKeyManagement.KeyLifecycle.RevokeLeakedKeys;

public static class RevokeLeakedKeysFailureCodes
{
    public const string LeakedPrefixAmbiguous = "LEAKED_PREFIX_AMBIGUOUS";
    public const string ValidationErrorIdentifierRequired = "VALIDATION_ERROR:leaked_key_identifier_required";
    public const string ValidationErrorApiKeyFormat = "VALIDATION_ERROR:api_key_format_invalid";
}
