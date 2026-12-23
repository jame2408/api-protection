using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.ListAlerts;

public static class ListAlertsEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/alerts",
            async (
                string tenantId,
                AlertStatus? status,
                Severity? severity,
                Guid? keyId,
                int? pageSize,
                string? cursor,
                IListAlertsHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var filter = new AlertListFilter(tenantId, status, severity, keyId);
                var result = await handler.HandleAsync(new ListAlertsQuery(filter, pageSize, cursor), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.AlertReaders));
    }
}
