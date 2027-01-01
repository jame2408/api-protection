using System.ComponentModel;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.ListAlerts;

public static class ListAlertsEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/alerts",
            async (
                string tenantId,
                [Description("只列該狀態的警報")] AlertStatus? status,
                [Description("只列該嚴重度的警報")] Severity? severity,
                [Description("只列該金鑰的警報")] Guid? keyId,
                [Description(PagingParameterDescriptions.PageSize)] int? pageSize,
                [Description(PagingParameterDescriptions.Cursor)] string? cursor,
                IListAlertsHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var filter = new AlertListFilter(tenantId, status, severity, keyId);
                var result = await handler.HandleAsync(new ListAlertsQuery(filter, pageSize, cursor), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.AlertReaders))
            .WithName("ListAlerts")
            .WithSummary("列出偵測警報")
            .WithDescription("偵測規則對本租戶金鑰發出的警報，依偵測時間由新到舊。")
            .WithTags("偵測警報")
            .Produces<PagedResponse<AlertView>>()
            .ProducesFailures(
                PagingFailureCodes.ValidationErrorCursorInvalid,
                PagingFailureCodes.ValidationErrorPageSizeTooLarge,
                PagingFailureCodes.ValidationErrorPageSizeTooSmall);
    }
}
