using System.ComponentModel;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Application;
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
                [Description("只列該狀態的告警")] AlertStatus? status,
                [Description("只列該類型的告警"), SecurityAlertTypeValues] string? type,
                [Description(PagingParameterDescriptions.PageSize)] int? pageSize,
                [Description(PagingParameterDescriptions.Cursor)] string? cursor,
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
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators))
            .WithName("ListSecurityAlerts")
            .WithSummary("列出安全事件告警")
            .WithDescription("由安全事件彙總的平台層級告警，依成立時間由新到舊。")
            .WithTags("安全事件告警")
            .Produces<PagedResponse<SecurityAlertView>>()
            .ProducesFailures(
                MonitoringFailureCodes.ValidationErrorUnknownType,
                PagingFailureCodes.ValidationErrorCursorInvalid,
                PagingFailureCodes.ValidationErrorPageSizeTooLarge,
                PagingFailureCodes.ValidationErrorPageSizeTooSmall);
    }
}
