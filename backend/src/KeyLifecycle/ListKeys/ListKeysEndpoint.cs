using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.ListKeys;

public static class ListKeysEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/consumers/{consumerId}/keys",
            async (
                string tenantId,
                string consumerId,
                string? environment,
                ApiKeyStatus? status,
                CredentialType? credentialType,
                int? pageSize,
                string? cursor,
                IListKeysHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var filter = new KeyListFilter(
                    tenantId, consumerId, environment, status, CredentialType: credentialType);
                var result = await handler.HandleAsync(new ListKeysQuery(filter, pageSize, cursor), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            // Consumer 限自身：路徑的 consumerId 由 TenantScopeFilter 比對（ADR-033 §2）。
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin"));
    }
}
