using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ApiKeyManagement.Monitoring.ListSecurityAlerts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.ResolveSecurityAlert;

public static class ResolveSecurityAlertEndpoint
{
    public record Request(
        [property: Description("處理結果；前後空白會去除"), Required, MaxLength(InputLimits.MaxTextLength)]
        string? Resolution);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/admin/security-alerts/{alertId:guid}/resolve",
            async (
                Guid alertId,
                Request request,
                ClaimsPrincipal user,
                IResolveSecurityAlertHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new ResolveSecurityAlertCommand(alertId, Actor.FromClaims(user), request.Resolution);
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators))
            .WithName("ResolveSecurityAlert")
            .WithSummary("結案安全事件告警")
            .WithDescription("`Open` 與 `Acknowledged` 可以結案。")
            .WithTags("安全事件告警")
            .Produces<SecurityAlertView>()
            .ProducesFailures(
                MonitoringFailureCodes.ValidationErrorResolutionRequired,
                MonitoringFailureCodes.ValidationErrorResolutionTooLong,
                MonitoringFailureCodes.NotFound,
                MonitoringFailureCodes.InvalidStateTransition);
    }
}
