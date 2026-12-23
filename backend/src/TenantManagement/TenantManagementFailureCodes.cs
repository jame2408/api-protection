namespace ApiKeyManagement.TenantManagement;

public static class TenantManagementFailureCodes
{
    public const string NotFound = "NOT_FOUND";
    public const string TenantNameDuplicate = "TENANT_NAME_DUPLICATE";
    public const string ConsumerNameDuplicate = "CONSUMER_NAME_DUPLICATE";
    public const string InvalidStateTransition = "INVALID_STATE_TRANSITION";
    public const string ValidationErrorNameEmpty = "VALIDATION_ERROR:name_empty";
    public const string ValidationErrorNameTooLong = "VALIDATION_ERROR:name_too_long";
    public const string ValidationErrorReasonEmpty = "VALIDATION_ERROR:reason_empty";
    public const string ValidationErrorReasonTooLong = "VALIDATION_ERROR:reason_too_long";
    public const string ValidationErrorDescriptionTooLong = "VALIDATION_ERROR:description_too_long";
    public const string ValidationErrorDescriptionRequired = "VALIDATION_ERROR:description_required";
}
