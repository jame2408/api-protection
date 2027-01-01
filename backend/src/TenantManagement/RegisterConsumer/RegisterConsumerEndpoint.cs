using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TenantManagement.RegisterConsumer;

public static class RegisterConsumerEndpoint
{
    public record Request(
        [property: Description("Consumer 名稱"), MaxLength(EntityName.MaxLength)]
        string Name,
        [property: Description("用途說明"), MaxLength(InputLimits.MaxTextLength)]
        string? Description);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/consumers",
            async (
                string tenantId,
                Request request,
                IRegisterConsumerHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new RegisterConsumerCommand(tenantId, request.Name, request.Description);
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Created(
                        $"/api/v1/tenants/{tenantId}/consumers/{result.Value.ConsumerId}", result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "PlatformAdmin"))
            .WithName("RegisterConsumer")
            .WithSummary("註冊 Consumer")
            .WithDescription("Consumer 是持有金鑰的系統或服務。名稱在同一租戶內不可重複。")
            .WithTags("Consumer")
            .Produces<RegisterConsumerResponse>(StatusCodes.Status201Created)
            .ProducesFailures(
                ConsumerValidationFailureCodes.TenantNotFound,
                ConsumerValidationFailureCodes.TenantSuspended,
                TenantManagementFailureCodes.ValidationErrorNameEmpty,
                TenantManagementFailureCodes.ValidationErrorNameTooLong,
                TenantManagementFailureCodes.ValidationErrorDescriptionTooLong,
                TenantManagementFailureCodes.ConsumerNameDuplicate);
    }
}
