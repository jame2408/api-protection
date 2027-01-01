using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.AlertSettings;

public static class AlertSettingsEndpoints
{
    private const string Route = "/api/v1/admin/security-alert-settings";

    public record UpdateRequest(
        [property: Description("仍在發生的告警再次通知的間隔（分鐘），5 到 1440"), Required]
        int? CooldownMinutes,
        [property: Description("五種告警類型各一條"), Required]
        IReadOnlyList<AlertRuleInput?>? Rules,
        [property: Description("查詢時取得的版本，原樣帶回"), Required]
        string? Version);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            Route,
            async (IGetAlertSettingsHandler handler, HttpContext httpContext, CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators))
            .WithName("GetSecurityAlertSettings")
            .WithSummary("查詢告警設定")
            .WithTags("安全事件告警")
            .Produces<AlertSettingsView>()
            .ProducesFailures();

        app.MapPut(
            Route,
            async (
                UpdateRequest request,
                IUpdateAlertSettingsHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new UpdateAlertSettingsCommand(
                    request.CooldownMinutes, request.Rules, request.Version, Actor.FromClaims(httpContext.User));

                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"))
            .WithName("UpdateSecurityAlertSettings")
            .WithSummary("更新告警設定")
            .WithDescription(
                "整份取代：`rules` 要五種類型各恰好一條，`version` 帶讀到的值；期間被別人改過回 409 `CONFLICT`。")
            .WithTags("安全事件告警")
            .Produces<AlertSettingsView>()
            .ProducesFailures(
                MonitoringFailureCodes.ValidationErrorSettingsInvalid,
                MonitoringFailureCodes.Conflict);
    }
}
