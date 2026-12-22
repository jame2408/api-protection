namespace ApiKeyManagement.Audit.SearchAuditLogs;

public static class SearchAuditLogsFailureCodes
{
    public const string ValidationErrorCursorInvalid = "VALIDATION_ERROR:cursor_invalid";
    public const string ValidationErrorPageSizeTooLarge = "VALIDATION_ERROR:page_size_too_large";
    public const string ValidationErrorPageSizeTooSmall = "VALIDATION_ERROR:page_size_too_small";
    public const string ValidationErrorUnknownAction = "VALIDATION_ERROR:unknown_action";
}
