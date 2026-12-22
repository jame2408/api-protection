using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TenantManagement.RegisterConsumer;

public static class RegisterConsumerEndpoint
{
    public record Request(string Name, string? Description);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/consumers",
            async (
                string tenantId,
                Request request,
                IRegisterConsumerHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new RegisterConsumerCommand(tenantId, request.Name, request.Description);
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Created(
                        $"/api/v1/tenants/{tenantId}/consumers/{result.Value.ConsumerId}", result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "PlatformAdmin"));
    }
}
