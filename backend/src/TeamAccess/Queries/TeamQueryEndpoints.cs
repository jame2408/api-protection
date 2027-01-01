using System.ComponentModel;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.Queries;

public static class TeamQueryEndpoints
{
    private static readonly string[] Readers = ["TenantAdmin", "Consumer", "PlatformAdmin", "SecurityAdmin"];

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/teams",
            async (
                string tenantId,
                [Description(PagingParameterDescriptions.PageSize)] int? pageSize,
                [Description(PagingParameterDescriptions.Cursor)] string? cursor,
                ITeamQueryHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.ListAsync(
                    tenantId, Viewer.From(httpContext.User), pageSize, cursor, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole(Readers))
            .WithName("ListTeams")
            .WithSummary("列出團隊")
            .WithDescription(
                "依建立時間由新到舊。`consumerId` 與 `adminSubjects` 只給有權看的人，其餘為 `null`："
                + "租戶與平台管理角色看得到全部，團隊的管理者看得到自己團隊的兩者，團隊所屬的 Consumer 看得到 `consumerId`。")
            .WithTags("團隊")
            .Produces<PagedResponse<TeamView>>()
            .ProducesFailures(
                PagingFailureCodes.ValidationErrorCursorInvalid,
                PagingFailureCodes.ValidationErrorPageSizeTooLarge,
                PagingFailureCodes.ValidationErrorPageSizeTooSmall);

        app.MapGet(
            "/api/v1/tenants/{tenantId}/teams/{teamId:guid}",
            async (
                string tenantId,
                Guid teamId,
                ITeamQueryHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.GetAsync(tenantId, teamId, Viewer.From(httpContext.User), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(Readers))
            .WithName("GetTeam")
            .WithSummary("查詢團隊")
            .WithDescription("`consumerId` 與 `adminSubjects` 只給有權看的人，其餘為 `null`。")
            .WithTags("團隊")
            .Produces<TeamView>()
            .ProducesFailures(TeamFailureCodes.TeamNotFound);

        app.MapGet(
            "/api/v1/tenants/{tenantId}/teams/{teamId:guid}/scopes",
            async (
                string tenantId,
                Guid teamId,
                ITeamQueryHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.ListScopesAsync(tenantId, teamId, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(Readers))
            .WithName("ListTeamScopes")
            .WithSummary("列出團隊的 scope")
            .WithDescription("團隊擁有與申請中的 scope，依名稱排序、不分頁。")
            .WithTags("Scope")
            .Produces<TeamScopesResponse>()
            .ProducesFailures(TeamFailureCodes.TeamNotFound);
    }
}
