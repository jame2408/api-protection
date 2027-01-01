using System.ComponentModel;
using ApiKeyManagement.Audit.Domain;

namespace ApiKeyManagement.Audit.SearchSecurityEvents;

public record SearchSecurityEventsQuery(SecurityEventFilter Filter, int? PageSize, string? Cursor);

public record SearchSecurityEventsResponse(IReadOnlyList<SecurityEventView> Events, string? NextCursor);

public record SecurityEventView(
    Guid EventId,
    [property: SecurityEventTypeValues] string Type,
    [property: Description("事件原因，值依 type 而定")] string? Reason,
    [property: Description("同一分鐘內相同事件合併的次數")] long Count,
    DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt,
    string? SourceIp, string? Subject, string? Role, string? TenantId, string? TargetTenantId, Guid? KeyId,
    string? Method, string? Route, string? UserAgent)
{
    public static SecurityEventView From(SecurityEventRecord row) => new(
        row.EventId, row.Type, Known(row.Reason), row.Count, row.FirstSeenAt, row.LastSeenAt, Known(row.SourceIp),
        Known(row.Subject), Known(row.Role), Known(row.TenantId), Known(row.TargetTenantId), row.KeyId,
        Known(row.Method), Known(row.Route), Known(row.UserAgent));

    private static string? Known(string value) => value.Length == 0 ? null : value;
}

public static class SearchSecurityEventsFailureCodes
{
    public const string ValidationErrorUnknownType = "VALIDATION_ERROR:unknown_type";
}
