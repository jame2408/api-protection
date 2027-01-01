using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.TenantManagement.CreateTenant;

public static class CreateTenantEndpoint
{
    public record Request(
        [property: Description("租戶名稱"), MaxLength(EntityName.MaxLength)]
        string Name);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/admin/tenants",
            async (
                Request request,
                ICreateTenantHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(new CreateTenantCommand(request.Name), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Created($"/api/v1/admin/tenants/{result.Value.TenantId}", result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"))
            .WithName("CreateTenant")
            .WithSummary("建立租戶")
            .WithDescription("租戶名稱全平台不可重複；前後空白會去除。")
            .WithTags("租戶")
            .Produces<CreateTenantResponse>(StatusCodes.Status201Created)
            .ProducesFailures(
                TenantManagementFailureCodes.ValidationErrorNameEmpty,
                TenantManagementFailureCodes.ValidationErrorNameTooLong,
                TenantManagementFailureCodes.TenantNameDuplicate);
    }
}
