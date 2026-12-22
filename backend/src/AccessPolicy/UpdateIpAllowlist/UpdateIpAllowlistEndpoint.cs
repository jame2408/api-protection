using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.AccessPolicy.UpdateIpAllowlist;

public static class UpdateIpAllowlistEndpoint
{
    public const string Route = "/api/v1/tenants/{tenantId}/keys/{keyId}/policy/ip-allowlist";

    public record Request(IReadOnlyList<string> IpAllowlist);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut(
            Route,
            async (
                string tenantId,
                Guid keyId,
                Request request,
                IUpdateIpAllowlistHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new UpdateIpAllowlistCommand(
                    tenantId,
                    keyId,
                    request.IpAllowlist,
                    httpContext.User.FindFirst("consumerId")?.Value);

                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin"));
    }
}
