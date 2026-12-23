using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.ChangeAdmins;

public static class ChangeAdminsEndpoint
{
    public record Request(IReadOnlyList<string>? AdminSubjects);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut(
            "/api/v1/tenants/{tenantId}/teams/{teamId:guid}/admins",
            async (
                string tenantId,
                Guid teamId,
                Request request,
                IChangeAdminsHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new ChangeAdminsCommand(
                    tenantId, teamId, request.AdminSubjects, Actor.FromClaims(httpContext.User));
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "PlatformAdmin"));
    }
}
