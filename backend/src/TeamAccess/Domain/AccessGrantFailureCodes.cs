namespace ApiKeyManagement.TeamAccess.Domain;

public static class AccessGrantFailureCodes
{
    public const string ScopeNotOwnedByProvider = "SCOPE_NOT_OWNED_BY_PROVIDER";
    public const string AlreadyExists = "ACCESS_GRANT_ALREADY_EXISTS";
    public const string NotFound = "NOT_FOUND";
    public const string InvalidStateTransition = "INVALID_STATE_TRANSITION";
    public const string ValidationErrorReasonEmpty = "VALIDATION_ERROR:reason_empty";
    public const string ValidationErrorReasonTooLong = "VALIDATION_ERROR:reason_too_long";
    public const string ValidationErrorScopesUnchanged = "VALIDATION_ERROR:scopes_unchanged";
    public const string ValidationErrorScopesEmpty = "VALIDATION_ERROR:scopes_empty";
    public const string ValidationErrorScopesTooMany = "VALIDATION_ERROR:scopes_too_many";
    public const string ValidationErrorJustificationEmpty = "VALIDATION_ERROR:justification_empty";
    public const string ValidationErrorJustificationTooLong = "VALIDATION_ERROR:justification_too_long";
    public const string ValidationErrorSelfRequest = "VALIDATION_ERROR:self_request";
}
