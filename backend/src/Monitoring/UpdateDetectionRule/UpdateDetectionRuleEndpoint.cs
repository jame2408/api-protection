using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.UpdateDetectionRule;

public static class UpdateDetectionRuleEndpoint
{
    public record Request(RuleConditionInput? Condition, string? Action, string? Cooldown);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut(
            "/api/v1/admin/detection-rules/{ruleId:guid}",
            async (
                Guid ruleId,
                Request request,
                IUpdateDetectionRuleHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new UpdateDetectionRuleCommand(
                    ruleId, request.Condition, request.Action, request.Cooldown);
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators));
    }
}
