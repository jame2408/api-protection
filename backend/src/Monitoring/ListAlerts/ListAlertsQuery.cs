using ApiKeyManagement.Monitoring.Domain;

namespace ApiKeyManagement.Monitoring.ListAlerts;

public record ListAlertsQuery(AlertListFilter Filter, int? PageSize, string? Cursor);
