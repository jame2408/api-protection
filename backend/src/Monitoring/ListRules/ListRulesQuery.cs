namespace ApiKeyManagement.Monitoring.ListRules;

public record ListRulesQuery(bool? IsActive, int? PageSize, string? Cursor);
