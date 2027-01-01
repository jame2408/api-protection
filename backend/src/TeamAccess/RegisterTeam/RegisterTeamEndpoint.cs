using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TeamAccess.RegisterTeam;

public static class RegisterTeamEndpoint
{
    public record Request(
        [property: Description("團隊名稱，租戶內不可重複"), MaxLength(200)]
        string Name,
        [property: Description("團隊對應的 Consumer")]
        string ConsumerId,
        [property: Description("團隊管理者的使用者 ID（權杖的 sub），重複值只留一筆")]
        [property: Required, MinLength(1), MaxLength(50)]
        IReadOnlyList<string>? AdminSubjects);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/teams",
            async (
                string tenantId,
                Request request,
                IRegisterTeamHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new RegisterTeamCommand(
                    tenantId, request.Name, request.ConsumerId, request.AdminSubjects,
                    Actor.FromClaims(httpContext.User));
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Created($"/api/v1/tenants/{tenantId}/teams/{result.Value.TeamId}", result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "PlatformAdmin"))
            .WithName("RegisterTeam")
            .WithSummary("註冊團隊")
            .WithDescription("團隊對應一個 Consumer，是 scope 的擁有者與授權的申請方。一個 Consumer 只能屬於一個團隊。")
            .WithTags("團隊")
            .Produces<TeamView>(StatusCodes.Status201Created)
            .ProducesFailures(
                ConsumerValidationFailureCodes.TenantNotFound,
                ConsumerValidationFailureCodes.TenantSuspended,
                ConsumerValidationFailureCodes.ConsumerNotFound,
                TeamFailureCodes.ValidationErrorNameInvalid,
                TeamFailureCodes.ValidationErrorAdminsEmpty,
                TeamFailureCodes.ValidationErrorAdminsTooMany,
                TeamFailureCodes.ValidationErrorAdminInvalid,
                TeamFailureCodes.NameDuplicate,
                TeamFailureCodes.ConsumerAlreadyLinked);
    }
}
