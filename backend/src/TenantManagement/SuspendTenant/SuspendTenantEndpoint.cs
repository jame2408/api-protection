using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TenantManagement.SuspendTenant;

public static class SuspendTenantEndpoint
{
    public record Request(
        [property: Description("暫停原因"), MaxLength(InputLimits.MaxTextLength)]
        string Reason);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/admin/tenants/{tenantId}/suspend",
            async (
                string tenantId,
                Request request,
                ISuspendTenantHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(new SuspendTenantCommand(tenantId, request.Reason), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"))
            .WithName("SuspendTenant")
            .WithSummary("暫停租戶")
            .WithDescription(
                "只有 `Active` 的租戶能暫停。暫停後不能註冊 Consumer、團隊或建立、輪替金鑰；"
                + "既有金鑰是否一併拒絕由平台設定 `suspendedTenantBlocksKeys` 決定。")
            .WithTags("租戶")
            .Produces<SuspendTenantResponse>()
            .ProducesFailures(
                TenantManagementFailureCodes.NotFound,
                TenantManagementFailureCodes.ValidationErrorReasonEmpty,
                TenantManagementFailureCodes.ValidationErrorReasonTooLong,
                TenantManagementFailureCodes.InvalidStateTransition);
    }
}
