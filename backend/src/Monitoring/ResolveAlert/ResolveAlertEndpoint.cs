using System.Security.Claims;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Monitoring.ResolveAlert;

public static class ResolveAlertEndpoint
{
    public record Request(string? Resolution);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/alerts/{alertId:guid}/resolve",
            async (
                string tenantId,
                Guid alertId,
                Request request,
                ClaimsPrincipal user,
                IResolveAlertHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new ResolveAlertCommand(
                    tenantId, alertId, Actor.FromClaims(user), request.Resolution);
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(MonitoringRoles.Administrators));
    }
}
