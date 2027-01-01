using System.ComponentModel;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.ListRules;

public static class ListRulesEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/admin/detection-rules",
            async (
                [Description("只列啟用或停用的規則")] bool? isActive,
                [Description(PagingParameterDescriptions.PageSize)] int? pageSize,
                [Description(PagingParameterDescriptions.Cursor)] string? cursor,
                IListRulesHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(new ListRulesQuery(isActive, pageSize, cursor), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators))
            .WithName("ListDetectionRules")
            .WithSummary("列出偵測規則")
            .WithDescription("依建立時間由新到舊。")
            .WithTags("偵測規則")
            .Produces<PagedResponse<DetectionRuleView>>()
            .ProducesFailures(
                PagingFailureCodes.ValidationErrorCursorInvalid,
                PagingFailureCodes.ValidationErrorPageSizeTooLarge,
                PagingFailureCodes.ValidationErrorPageSizeTooSmall);
    }
}
