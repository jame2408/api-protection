using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.CreateDetectionRule;

public static class CreateDetectionRuleEndpoint
{
    public record Request(
        [property: Description("規則名稱，不可重複"), Required, MaxLength(200)]
        string? Name,
        [property: Description("觸發條件"), Required]
        RuleConditionInput? Condition,
        [property: Description("觸發時的處置：Lock 鎖定金鑰，Notify 只通知"), Required, RuleActionValues]
        string? Action,
        [property: Description("同一規則對同一把金鑰再次觸發前的間隔，ISO 8601 Duration，大於 0、不超過 30 天"), Required]
        string? Cooldown);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/admin/detection-rules",
            async (
                Request request,
                ICreateDetectionRuleHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new CreateDetectionRuleCommand(
                    request.Name, request.Condition, request.Action, request.Cooldown);
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Created($"/api/v1/admin/detection-rules/{result.Value.RuleId}", result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators))
            .WithName("CreateDetectionRule")
            .WithSummary("建立偵測規則")
            .WithDescription(
                "規則全平台適用，建立後即啟用。基線每小時計算一次、取最近 7 天；金鑰未滿 7 天或基線為 0 時，基線規則不觸發。")
            .WithTags("偵測規則")
            .Produces<DetectionRuleView>(StatusCodes.Status201Created)
            .ProducesFailures(
                MonitoringFailureCodes.ValidationErrorNameEmpty,
                MonitoringFailureCodes.ValidationErrorNameTooLong,
                MonitoringFailureCodes.ValidationErrorConditionInvalid,
                MonitoringFailureCodes.ValidationErrorActionInvalid,
                MonitoringFailureCodes.ValidationErrorCooldownNotPositive,
                MonitoringFailureCodes.RuleNameDuplicate);
    }
}
