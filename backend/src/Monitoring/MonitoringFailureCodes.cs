namespace ApiKeyManagement.Monitoring;

public static class MonitoringFailureCodes
{
    public const string Conflict = "CONFLICT";
    public const string InvalidStateTransition = "INVALID_STATE_TRANSITION";
    public const string NotFound = "NOT_FOUND";
    public const string RuleNameDuplicate = "RULE_NAME_DUPLICATE";
    public const string ValidationErrorActionInvalid = "VALIDATION_ERROR:action_invalid";
    public const string ValidationErrorConditionInvalid = "VALIDATION_ERROR:condition_invalid";
    public const string ValidationErrorCooldownNotPositive = "VALIDATION_ERROR:cooldown_not_positive";
    public const string ValidationErrorNoUpdateFields = "VALIDATION_ERROR:no_update_fields";
    public const string ValidationErrorIsActiveRequired = "VALIDATION_ERROR:is_active_required";
    public const string ValidationErrorResolutionRequired = "VALIDATION_ERROR:resolution_required";
    public const string ValidationErrorResolutionTooLong = "VALIDATION_ERROR:resolution_too_long";
    public const string ValidationErrorNameEmpty = "VALIDATION_ERROR:name_empty";
    public const string ValidationErrorNameTooLong = "VALIDATION_ERROR:name_too_long";
    public const string ValidationErrorSettingsInvalid = "VALIDATION_ERROR:settings_invalid";
    public const string ValidationErrorUnknownType = "VALIDATION_ERROR:unknown_type";
}
