using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.ListKeys;

public static class ListKeysEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/consumers/{consumerId}/keys",
            async (
                string tenantId,
                string consumerId,
                [Description("只列該環境的金鑰"), AllowedValues("Sandbox", "Production")]
                string? environment,
                [Description("只列該狀態的金鑰")] ApiKeyStatus? status,
                [Description("只列該憑證類型的金鑰")] CredentialType? credentialType,
                [Description(PagingParameterDescriptions.PageSize)] int? pageSize,
                [Description(PagingParameterDescriptions.Cursor)] string? cursor,
                IListKeysHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var filter = new KeyListFilter(
                    tenantId, consumerId, environment, status, CredentialType: credentialType);
                var result = await handler.HandleAsync(new ListKeysQuery(filter, pageSize, cursor), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            // Consumer 限自身：路徑的 consumerId 由 TenantScopeFilter 比對（ADR-033 §2）。
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin"))
            .AllowAgents()
            .WithName("ListConsumerKeys")
            .WithSummary("列出 Consumer 的金鑰")
            .WithDescription("依建立時間由新到舊。不回傳金鑰內容。Consumer 只能查自己的。")
            .WithTags("金鑰")
            .Produces<PagedResponse<KeySummaryView>>()
            .ProducesFailures(
                PagingFailureCodes.ValidationErrorCursorInvalid,
                PagingFailureCodes.ValidationErrorPageSizeTooLarge,
                PagingFailureCodes.ValidationErrorPageSizeTooSmall);
    }
}
