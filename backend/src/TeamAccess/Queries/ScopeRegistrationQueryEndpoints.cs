using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.Queries;

public static class ScopeRegistrationQueryEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/admin/scopes",
            async (
                ScopeStatus? status,
                bool? owned,
                string? name,
                int? pageSize,
                string? cursor,
                IScopeRegistrationQueryHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var query = new ListScopeRegistrationsQuery(
                    new ScopeRegistrationFilter(status, owned, name), pageSize, cursor);
                var result = await handler.ListAsync(query, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin", "SecurityAdmin"));
    }
}
