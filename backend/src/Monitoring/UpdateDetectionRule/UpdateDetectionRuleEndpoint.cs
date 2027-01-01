using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.UpdateDetectionRule;

public static class UpdateDetectionRuleEndpoint
{
    public record Request(
        [property: Description("新的觸發條件")]
        RuleConditionInput? Condition,
        [property: Description("觸發時的處置：Lock 鎖定金鑰，Notify 只通知"), RuleActionValues]
        string? Action,
        [property: Description("同一規則對同一把金鑰再次觸發前的間隔，ISO 8601 Duration，大於 0、不超過 30 天")]
        string? Cooldown);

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
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators))
            .WithName("UpdateDetectionRule")
            .WithSummary("更新偵測規則")
            .WithDescription(
                "部分更新：`condition`、`action`、`cooldown` 至少給一項，沒給的維持原值。`condition` 整體取代；名稱不能改。")
            .WithTags("偵測規則")
            .Produces<DetectionRuleView>()
            .ProducesFailures(
                MonitoringFailureCodes.NotFound,
                MonitoringFailureCodes.ValidationErrorNoUpdateFields,
                MonitoringFailureCodes.ValidationErrorConditionInvalid,
                MonitoringFailureCodes.ValidationErrorActionInvalid,
                MonitoringFailureCodes.ValidationErrorCooldownNotPositive);
    }
}
