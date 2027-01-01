using System.Security.Claims;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.AcknowledgeAlert;

public static class AcknowledgeAlertEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/alerts/{alertId:guid}/acknowledge",
            async (
                string tenantId,
                Guid alertId,
                ClaimsPrincipal user,
                IAcknowledgeAlertHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new AcknowledgeAlertCommand(tenantId, alertId, Actor.FromClaims(user));
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators))
            .WithName("AcknowledgeAlert")
            .WithSummary("確認偵測警報")
            .WithDescription("只適用 `Open`。")
            .WithTags("偵測警報")
            .Produces<AcknowledgeAlertResponse>()
            .ProducesFailures(
                MonitoringFailureCodes.NotFound,
                MonitoringFailureCodes.InvalidStateTransition);
    }
}
