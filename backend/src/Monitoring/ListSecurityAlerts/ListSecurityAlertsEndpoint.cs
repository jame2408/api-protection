using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.ListSecurityAlerts;

public static class ListSecurityAlertsEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/admin/security-alerts",
            async (
                AlertStatus? status,
                string? type,
                int? pageSize,
                string? cursor,
                IListSecurityAlertsHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var filter = new SecurityEventAlertFilter(status, type);
                var result = await handler.HandleAsync(
                    new ListSecurityAlertsQuery(filter, pageSize, cursor), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators));
    }
}
