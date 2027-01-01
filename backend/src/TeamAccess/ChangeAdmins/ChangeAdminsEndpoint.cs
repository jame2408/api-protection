using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.ChangeAdmins;

public static class ChangeAdminsEndpoint
{
    public record Request(
        [property: Description("新的管理者名單（權杖的 sub），重複值只留一筆")]
        [property: Required, MinLength(1), MaxLength(50)]
        IReadOnlyList<string>? AdminSubjects);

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
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "PlatformAdmin"))
            .WithName("ChangeTeamAdmins")
            .WithSummary("更換團隊管理者")
            .WithDescription("整份取代管理者名單。")
            .WithTags("團隊")
            .Produces<TeamView>()
            .ProducesFailures(
                TeamFailureCodes.TeamNotFound,
                TeamFailureCodes.ValidationErrorAdminsEmpty,
                TeamFailureCodes.ValidationErrorAdminsTooMany,
                TeamFailureCodes.ValidationErrorAdminInvalid);
    }
}
