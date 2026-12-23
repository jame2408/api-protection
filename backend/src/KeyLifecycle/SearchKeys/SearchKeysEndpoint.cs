using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.SearchKeys;

public static class SearchKeysEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/keys",
            async (
                string tenantId,
                ApiKeyStatus? status,
                string? environment,
                string? consumerId,
                string? name,
                DateTimeOffset? expiresBefore,
                DateTimeOffset? unusedSince,
                CredentialType? credentialType,
                int? pageSize,
                string? cursor,
                ISearchKeysHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var filter = new KeyListFilter(
                    tenantId, consumerId, environment, status, name, expiresBefore, unusedSince, credentialType);
                var result = await handler.HandleAsync(new SearchKeysQuery(filter, pageSize, cursor), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "SecurityAdmin", "PlatformAdmin"));
    }
}
