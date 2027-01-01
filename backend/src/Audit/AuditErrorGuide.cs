using ApiKeyManagement.Audit.RequestAuditExport;
using ApiKeyManagement.Audit.SearchAuditLogs;
using ApiKeyManagement.Audit.SignOutUser;
using ApiKeyManagement.SharedWeb;
using static ApiKeyManagement.SharedWeb.RetryAdvice;

namespace ApiKeyManagement.Audit;

internal static class AuditErrorGuide
{
    public static readonly ErrorGuide Instance = new(new Dictionary<string, ErrorExplanation>
    {
        [RequestAuditExportFailureCodes.ExportLimitExceeded] = new(ReloadFirst,
            "這個租戶處理中的匯出已達 3 個。",
            "查詢既有匯出，有一個結束後再送。"),
        [RequestAuditExportFailureCodes.ValidationErrorTimeRangeRequired] = new(FixInput,
            "缺 `timeFrom` 或 `timeTo`。",
            "兩個都填。"),
        [RequestAuditExportFailureCodes.ValidationErrorTimeRangeInvalid] = new(FixInput,
            "`timeFrom` 晚於 `timeTo`。",
            "修正時間範圍。"),
        [RequestAuditExportFailureCodes.ValidationErrorFormatUnsupported] = new(FixInput,
            "`format` 不是 `JSON` 或 `CSV`（區分大小寫）。",
            "改用這兩個值之一。"),
        [SearchAuditLogsFailureCodes.ValidationErrorUnknownAction] = new(FixInput,
            "查詢參數 `action` 不是已知的稽核動作。",
            "改用文件列出的值，或省略。"),
        [SignOutUserFailureCodes.ValidationErrorSubjectRequired] = new(FixInput,
            "缺 `subject`。",
            "填使用者權杖的 `sub`。"),
        [SignOutUserFailureCodes.ValidationErrorSubjectTooLong] = new(FixInput,
            "`subject` 超過 200 字元。",
            "確認填的是權杖的 `sub`。"),
        [SignOutUserFailureCodes.ValidationErrorReasonRequired] = new(FixInput,
            "缺 `reason`。",
            "填入理由。"),
    });
}
