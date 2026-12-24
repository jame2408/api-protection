using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.AlertSettings;

public static class AlertSettingsEndpoints
{
    private const string Route = "/api/v1/admin/security-alert-settings";

    public record UpdateRequest(int? CooldownMinutes, IReadOnlyList<AlertRuleInput?>? Rules, string? Version);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            Route,
            async (IGetAlertSettingsHandler handler, HttpContext httpContext, CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators));

        app.MapPut(
            Route,
            async (
                UpdateRequest request,
                IUpdateAlertSettingsHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new UpdateAlertSettingsCommand(
                    request.CooldownMinutes, request.Rules, request.Version, Actor.FromClaims(httpContext.User));

                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"));
    }
}
