using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TenantManagement.GetConsumer;

public static class GetConsumerEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/consumers/{consumerId}",
            async (
                string tenantId,
                string consumerId,
                IGetConsumerHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(tenantId, consumerId, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            // Consumer 限自身：路徑的 consumerId 由 TenantScopeFilter 比對（ADR-033 §2）。
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin", "SecurityAdmin"))
            .AllowAgents()
            .WithName("GetConsumer")
            .WithSummary("查詢 Consumer")
            .WithDescription("Consumer 角色只能查自己。")
            .WithTags("Consumer")
            .Produces<ConsumerView>()
            .ProducesFailures(TenantManagementFailureCodes.NotFound);
    }
}
