using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TenantManagement.UpdateConsumer;

public static class UpdateConsumerEndpoint
{
    public record Request(
        [property: Description("Consumer 名稱"), MaxLength(EntityName.MaxLength)]
        string Name,
        [property: Description("用途說明，可為空字串"), Required, MaxLength(InputLimits.MaxTextLength)]
        string? Description);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut(
            "/api/v1/tenants/{tenantId}/consumers/{consumerId}",
            async (
                string tenantId,
                string consumerId,
                Request request,
                IUpdateConsumerHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new UpdateConsumerCommand(tenantId, consumerId, request.Name, request.Description);
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "PlatformAdmin"))
            .WithName("UpdateConsumer")
            .WithSummary("更新 Consumer")
            .WithDescription("整份取代，`name` 與 `description` 都要帶。")
            .WithTags("Consumer")
            .Produces<UpdateConsumerResponse>()
            .ProducesFailures(
                TenantManagementFailureCodes.NotFound,
                TenantManagementFailureCodes.ValidationErrorNameEmpty,
                TenantManagementFailureCodes.ValidationErrorNameTooLong,
                TenantManagementFailureCodes.ValidationErrorDescriptionRequired,
                TenantManagementFailureCodes.ValidationErrorDescriptionTooLong,
                TenantManagementFailureCodes.ConsumerNameDuplicate);
    }
}
