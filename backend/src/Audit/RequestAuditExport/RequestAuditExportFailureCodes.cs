namespace ApiKeyManagement.Audit.RequestAuditExport;

public static class RequestAuditExportFailureCodes
{
    public const string ExportLimitExceeded = "EXPORT_LIMIT_EXCEEDED";
    public const string ValidationErrorTimeRangeRequired = "VALIDATION_ERROR:time_range_required";
    public const string ValidationErrorTimeRangeInvalid = "VALIDATION_ERROR:time_range_invalid";
    public const string ValidationErrorFormatUnsupported = "VALIDATION_ERROR:format_unsupported";
}
