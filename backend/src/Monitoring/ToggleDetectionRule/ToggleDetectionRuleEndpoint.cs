using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.ToggleDetectionRule;

public static class ToggleDetectionRuleEndpoint
{
    public record Request(
        [property: Description("true 啟用，false 停用"), Required]
        bool? IsActive);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/admin/detection-rules/{ruleId:guid}/toggle",
            async (
                Guid ruleId,
                Request request,
                IToggleDetectionRuleHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(
                    new ToggleDetectionRuleCommand(ruleId, request.IsActive), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators))
            .WithName("ToggleDetectionRule")
            .WithSummary("啟用或停用偵測規則")
            .WithTags("偵測規則")
            .Produces<ToggleDetectionRuleResponse>()
            .ProducesFailures(
                MonitoringFailureCodes.ValidationErrorIsActiveRequired,
                MonitoringFailureCodes.NotFound);
    }
}
