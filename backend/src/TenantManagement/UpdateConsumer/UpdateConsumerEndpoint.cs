using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TenantManagement.UpdateConsumer;

public static class UpdateConsumerEndpoint
{
    public record Request(string Name, string? Description);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut(
            "/api/v1/tenants/{tenantId}/consumers/{consumerId}",
            async (
                string tenantId,
                string consumerId,
                Request request,
                IUpdateConsumerHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new UpdateConsumerCommand(tenantId, consumerId, request.Name, request.Description);
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "PlatformAdmin"));
    }
}
