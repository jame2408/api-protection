using System.ComponentModel;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TenantManagement.ListConsumers;

public static class ListConsumersEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/consumers",
            async (
                string tenantId,
                [Description(PagingParameterDescriptions.PageSize)] int? pageSize,
                [Description(PagingParameterDescriptions.Cursor)] string? cursor,
                IListConsumersHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(new ListConsumersQuery(tenantId, pageSize, cursor), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "PlatformAdmin", "SecurityAdmin"))
            .AllowAgents()
            .WithName("ListConsumers")
            .WithSummary("列出 Consumer")
            .WithDescription("依建立時間由新到舊。")
            .WithTags("Consumer")
            .Produces<PagedResponse<ConsumerView>>()
            .ProducesFailures(
                PagingFailureCodes.ValidationErrorCursorInvalid,
                PagingFailureCodes.ValidationErrorPageSizeTooLarge,
                PagingFailureCodes.ValidationErrorPageSizeTooSmall);
    }
}
