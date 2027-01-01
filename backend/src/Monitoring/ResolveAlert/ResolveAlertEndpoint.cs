using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.ResolveAlert;

public static class ResolveAlertEndpoint
{
    public record Request(
        [property: Description("處理結果；前後空白會去除"), Required, MaxLength(InputLimits.MaxTextLength)]
        string? Resolution);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/alerts/{alertId:guid}/resolve",
            async (
                string tenantId,
                Guid alertId,
                Request request,
                ClaimsPrincipal user,
                IResolveAlertHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new ResolveAlertCommand(
                    tenantId, alertId, Actor.FromClaims(user), request.Resolution);
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators))
            .WithName("ResolveAlert")
            .WithSummary("結案偵測警報")
            .WithDescription("`Open` 與 `Acknowledged` 可以結案。")
            .WithTags("偵測警報")
            .Produces<ResolveAlertResponse>()
            .ProducesFailures(
                MonitoringFailureCodes.ValidationErrorResolutionRequired,
                MonitoringFailureCodes.ValidationErrorResolutionTooLong,
                MonitoringFailureCodes.NotFound,
                MonitoringFailureCodes.InvalidStateTransition);
    }
}
