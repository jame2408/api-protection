using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.GetKey;

public static class GetKeyEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/keys/{keyId}",
            async (
                string tenantId,
                Guid keyId,
                IGetKeyHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var query = new GetKeyQuery(tenantId, keyId, httpContext.User.RestrictedConsumerId());
                var result = await handler.HandleAsync(query, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin", "SecurityAdmin"));
    }
}
