using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.AccessPolicy.UpdateRateLimit;

public static class UpdateRateLimitEndpoint
{
    public const string Route = "/api/v1/tenants/{tenantId}/keys/{keyId}/policy/rate-limit";

    public record Request(int QuotaLimit, string QuotaPeriod, int RateLimit, int BurstLimit);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut(
            Route,
            async (
                string tenantId,
                Guid keyId,
                Request request,
                IUpdateRateLimitHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new UpdateRateLimitCommand(
                    tenantId,
                    keyId,
                    request.QuotaLimit,
                    request.QuotaPeriod,
                    request.RateLimit,
                    request.BurstLimit,
                    httpContext.User.FindFirst("consumerId")?.Value);

                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin"));
    }
}
