using System.ComponentModel;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.Queries;

public static class AccessGrantQueryEndpoints
{
    private static readonly string[] Readers = ["TenantAdmin", "Consumer", "PlatformAdmin", "SecurityAdmin"];

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/access-grants",
            async (
                string tenantId,
                [Description("只列該提供方團隊的授權")] Guid? providerTeamId,
                [Description("只列該使用方團隊的授權")] Guid? consumerTeamId,
                [Description("只列該狀態的授權")] AccessGrantStatus? status,
                [Description(PagingParameterDescriptions.PageSize)] int? pageSize,
                [Description(PagingParameterDescriptions.Cursor)] string? cursor,
                IAccessGrantQueryHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var query = new ListAccessGrantsQuery(
                    tenantId, providerTeamId, consumerTeamId, status, Viewer.From(httpContext.User),
                    pageSize, cursor);
                var result = await handler.ListAsync(query, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole(Readers))
            .WithName("ListAccessGrants")
            .WithSummary("列出存取授權")
            .WithDescription(
                "依建立時間由新到舊。租戶與平台管理角色看得到全部，其他人只看得到自己管理或所屬 Consumer 的團隊相關者。")
            .WithTags("存取授權")
            .Produces<PagedResponse<AccessGrantView>>()
            .ProducesFailures(
                PagingFailureCodes.ValidationErrorCursorInvalid,
                PagingFailureCodes.ValidationErrorPageSizeTooLarge,
                PagingFailureCodes.ValidationErrorPageSizeTooSmall);

        app.MapGet(
            "/api/v1/tenants/{tenantId}/access-grants/{grantId:guid}",
            async (
                string tenantId,
                Guid grantId,
                IAccessGrantQueryHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.GetAsync(tenantId, grantId, Viewer.From(httpContext.User), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(Readers))
            .WithName("GetAccessGrant")
            .WithSummary("查詢存取授權")
            .WithTags("存取授權")
            .Produces<AccessGrantView>()
            .ProducesFailures(
                AccessGrantFailureCodes.NotFound,
                TeamFailureCodes.TeamNotFound);
    }
}
