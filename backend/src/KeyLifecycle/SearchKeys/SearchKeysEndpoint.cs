using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.SearchKeys;

public static class SearchKeysEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/keys",
            async (
                string tenantId,
                [Description("只列該狀態的金鑰")] ApiKeyStatus? status,
                [Description("只列該環境的金鑰"), AllowedValues("Sandbox", "Production")]
                string? environment,
                [Description("只列該 Consumer 的金鑰")] string? consumerId,
                [Description("名稱包含比對，不分大小寫；% 與 _ 視為一般字元")] string? name,
                [Description("只列在這個時間之前到期的金鑰")] DateTimeOffset? expiresBefore,
                [Description("只列這個時間之後沒用過的金鑰（含建立得更早且從未使用者）")]
                DateTimeOffset? unusedSince,
                [Description("只列該憑證類型的金鑰")] CredentialType? credentialType,
                [Description(PagingParameterDescriptions.PageSize)] int? pageSize,
                [Description(PagingParameterDescriptions.Cursor)] string? cursor,
                ISearchKeysHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var filter = new KeyListFilter(
                    tenantId, consumerId, environment, status, name, expiresBefore, unusedSince, credentialType);
                var result = await handler.HandleAsync(new SearchKeysQuery(filter, pageSize, cursor), cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value.ToResponse());
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "SecurityAdmin", "PlatformAdmin"))
            .AllowAgents()
            .WithName("SearchKeys")
            .WithSummary("跨 Consumer 搜尋金鑰")
            .WithDescription("搜尋整個租戶的金鑰，依建立時間由新到舊。")
            .WithTags("金鑰")
            .Produces<PagedResponse<TenantKeySummaryView>>()
            .ProducesFailures(
                PagingFailureCodes.ValidationErrorCursorInvalid,
                PagingFailureCodes.ValidationErrorPageSizeTooLarge,
                PagingFailureCodes.ValidationErrorPageSizeTooSmall);
    }
}
