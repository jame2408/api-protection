using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.ListScopes;

public static class ListScopesEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/scopes",
            async (IListScopesHandler handler, HttpContext httpContext, CancellationToken cancel) =>
            {
                var user = httpContext.User;
                // 混有租戶角色時從嚴（同 TenantScopeFilter）。
                var query = new ListScopesQuery(
                    user.FindFirst("tenantId")?.Value,
                    SeesAll: !user.IsInRole("TenantAdmin") && !user.IsInRole("Consumer"));
                var result = await handler.HandleAsync(query, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy =>
                policy.RequireRole("PlatformAdmin", "SecurityAdmin", "TenantAdmin", "Consumer"))
            .AllowAgents()
            .WithName("ListScopes")
            .WithSummary("列出可指派的 scope")
            .WithDescription(
                "建立金鑰時可用的 scope，依名稱排序、不分頁。租戶角色只看得到沒有擁有者的與自己租戶團隊擁有的。"
                + "`requiresSignature` 為 true 的 scope 只能發給 `Signature` 金鑰。")
            .WithTags("Scope")
            .Produces<ListScopesResponse>()
            .ProducesFailures();
    }
}
