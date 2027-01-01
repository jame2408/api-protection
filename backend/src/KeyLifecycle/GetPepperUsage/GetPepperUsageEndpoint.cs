using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.GetPepperUsage;

public static class GetPepperUsageEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/admin/pepper-usage",
            async (IGetPepperUsageHandler handler, HttpContext httpContext, CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin", "SecurityAdmin"))
            .WithName("GetPepperUsage")
            .WithSummary("查詢仍使用舊 pepper 的金鑰數")
            .WithDescription("更換雜湊用的 pepper 時使用。`keysNotOnCurrentPepper` 為 0 才能移除舊的 pepper。")
            .WithTags("平台設定")
            .Produces<PepperUsageResponse>()
            .ProducesFailures();
    }
}
