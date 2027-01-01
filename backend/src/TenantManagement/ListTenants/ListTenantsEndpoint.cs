using System.ComponentModel;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TenantManagement.ListTenants;

public static class ListTenantsEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/admin/tenants",
            async (
                [Description("只列該狀態的租戶")] TenantStatus? status,
                [Description("名稱包含比對，不分大小寫；% 與 _ 視為一般字元")] string? name,
                [Description(PagingParameterDescriptions.PageSize)] int? pageSize,
                [Description(PagingParameterDescriptions.Cursor)] string? cursor,
                IListTenantsHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var filter = new TenantListFilter(status, name);
                var result = await handler.HandleAsync(new ListTenantsQuery(filter, pageSize, cursor), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin", "SecurityAdmin"))
            .WithName("ListTenants")
            .WithSummary("列出租戶")
            .WithDescription("依建立時間由新到舊。")
            .WithTags("租戶")
            .Produces<PagedResponse<TenantView>>()
            .ProducesFailures(
                PagingFailureCodes.ValidationErrorCursorInvalid,
                PagingFailureCodes.ValidationErrorPageSizeTooLarge,
                PagingFailureCodes.ValidationErrorPageSizeTooSmall);
    }
}
