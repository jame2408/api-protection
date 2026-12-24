using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.Settings;

public static class SettingsEndpoints
{
    public const string Route = "/api/v1/admin/settings";

    public record UpdateRequest(
        int? MaxGracePeriodDays,
        bool? SuspendedTenantBlocksKeys,
        int? SecurityEventRetentionDays,
        int? ManagementRequestsPerMinute,
        int? HeavyOperationsPerMinute,
        int? AnonymousRequestsPerMinute,
        string? Version);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            Route,
            async (IGetSettingsHandler handler, HttpContext httpContext, CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin", "SecurityAdmin"));

        app.MapPut(
            Route,
            async (
                UpdateRequest request,
                IUpdateSettingsHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new UpdateSettingsCommand(
                    request.MaxGracePeriodDays,
                    request.SuspendedTenantBlocksKeys,
                    request.SecurityEventRetentionDays,
                    request.ManagementRequestsPerMinute,
                    request.HeavyOperationsPerMinute,
                    request.AnonymousRequestsPerMinute,
                    request.Version,
                    Actor.FromClaims(httpContext.User));

                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"));
    }
}
