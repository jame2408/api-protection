using System.ComponentModel;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.Queries;

public static class ScopeRegistrationQueryEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/admin/scopes",
            async (
                [Description("只列該狀態的 scope")] ScopeStatus? status,
                [Description("true 只列有擁有者的，false 只列沒有擁有者的")] bool? owned,
                [Description("名稱部分符合，不分大小寫")] string? name,
                [Description(PagingParameterDescriptions.PageSize)] int? pageSize,
                [Description(PagingParameterDescriptions.Cursor)] string? cursor,
                IScopeRegistrationQueryHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var query = new ListScopeRegistrationsQuery(
                    new ScopeRegistrationFilter(status, owned, name), pageSize, cursor);
                var result = await handler.ListAsync(query, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin", "SecurityAdmin"))
            .WithName("ListScopeRegistrations")
            .WithSummary("查詢 scope 登錄")
            .WithDescription("所有 scope 與其狀態、擁有者，依名稱遞增。")
            .WithTags("Scope")
            .Produces<PagedResponse<ScopeRegistrationView>>()
            .ProducesFailures(
                PagingFailureCodes.ValidationErrorCursorInvalid,
                PagingFailureCodes.ValidationErrorPageSizeTooLarge,
                PagingFailureCodes.ValidationErrorPageSizeTooSmall);
    }
}
