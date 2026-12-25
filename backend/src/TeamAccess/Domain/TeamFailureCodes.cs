namespace ApiKeyManagement.TeamAccess.Domain;

public static class TeamFailureCodes
{
    public const string ValidationErrorAdminsEmpty = "VALIDATION_ERROR:admins_empty";
    public const string ValidationErrorAdminsTooMany = "VALIDATION_ERROR:admins_too_many";
    public const string ValidationErrorAdminInvalid = "VALIDATION_ERROR:admin_invalid";
    public const string ValidationErrorNameInvalid = "VALIDATION_ERROR:name_invalid";
    public const string TeamNotFound = "NOT_FOUND";
    public const string Forbidden = "FORBIDDEN";
    public const string ValidationErrorScopeNameInvalid = "VALIDATION_ERROR:scope_name_invalid";
    public const string ScopeNameDuplicate = "SCOPE_NAME_DUPLICATE";
    public const string ScopePendingLimitExceeded = "SCOPE_PENDING_LIMIT_EXCEEDED";
    public const string ScopeNotFound = "NOT_FOUND";
    /// <summary>Review applies to pending scopes only; a change of owner to approved ones only.</summary>
    public const string ScopeInvalidStateTransition = "INVALID_STATE_TRANSITION";
    public const string ScopeInUse = "SCOPE_IN_USE";
    public const string ScopeInActiveGrant = "SCOPE_IN_ACTIVE_GRANT";
    public const string NameDuplicate = "TEAM_NAME_DUPLICATE";
    public const string ConsumerAlreadyLinked = "TEAM_CONSUMER_ALREADY_LINKED";
}
