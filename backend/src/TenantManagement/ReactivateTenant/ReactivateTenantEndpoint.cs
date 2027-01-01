using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TenantManagement.ReactivateTenant;

public static class ReactivateTenantEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/admin/tenants/{tenantId}/reactivate",
            async (
                string tenantId,
                IReactivateTenantHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(new ReactivateTenantCommand(tenantId), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"))
            .WithName("ReactivateTenant")
            .WithSummary("重新啟用租戶")
            .WithDescription("只有 `Suspended` 的租戶能重新啟用。")
            .WithTags("租戶")
            .Produces<ReactivateTenantResponse>()
            .ProducesFailures(
                TenantManagementFailureCodes.NotFound,
                TenantManagementFailureCodes.InvalidStateTransition);
    }
}
