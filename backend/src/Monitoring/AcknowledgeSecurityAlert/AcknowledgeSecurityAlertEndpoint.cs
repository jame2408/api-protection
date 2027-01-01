using System.Security.Claims;
using ApiKeyManagement.Monitoring.ListSecurityAlerts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.AcknowledgeSecurityAlert;

public static class AcknowledgeSecurityAlertEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/admin/security-alerts/{alertId:guid}/acknowledge",
            async (
                Guid alertId,
                ClaimsPrincipal user,
                IAcknowledgeSecurityAlertHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new AcknowledgeSecurityAlertCommand(alertId, Actor.FromClaims(user));
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators))
            .WithName("AcknowledgeSecurityAlert")
            .WithSummary("確認安全事件告警")
            .WithDescription("只適用 `Open`。確認後不再重複通知。")
            .WithTags("安全事件告警")
            .Produces<SecurityAlertView>()
            .ProducesFailures(
                MonitoringFailureCodes.NotFound,
                MonitoringFailureCodes.InvalidStateTransition);
    }
}
