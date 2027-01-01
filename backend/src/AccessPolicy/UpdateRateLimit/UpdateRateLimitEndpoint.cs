using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.AccessPolicy.UpdateRateLimit;

public static class UpdateRateLimitEndpoint
{
    public const string Route = "/api/v1/tenants/{tenantId}/keys/{keyId}/policy/rate-limit";

    public record Request(
        [property: Description("週期內的總請求次數上限"), Range(1, int.MaxValue)]
        int QuotaLimit,
        [property: Description("配額週期"), AllowedValues("PT1M", "PT1H", "P1D", "P1M")]
        string QuotaPeriod,
        [property: Description("每秒請求數上限"), Range(1, int.MaxValue)]
        int RateLimit,
        [property: Description("突發容忍量，不得小於 rateLimit"), Range(1, int.MaxValue)]
        int BurstLimit);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut(
            Route,
            async (
                string tenantId,
                Guid keyId,
                Request request,
                IUpdateRateLimitHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new UpdateRateLimitCommand(
                    tenantId,
                    keyId,
                    request.QuotaLimit,
                    request.QuotaPeriod,
                    request.RateLimit,
                    request.BurstLimit,
                    httpContext.User.RestrictedConsumerId());

                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin"))
            .WithName("UpdateKeyRateLimit")
            .WithSummary("更新金鑰的速率限制")
            .WithDescription("整份取代，四個欄位都要給。限制由 Gateway 執行。Consumer 只能改自己的金鑰。")
            .WithTags("存取策略")
            .Produces<UpdateRateLimitResponse>()
            .ProducesFailures(
                PolicyFailureCodes.PolicyNotFound,
                PolicyFailureCodes.Forbidden,
                PolicyFailureCodes.KeyInTerminalState,
                PolicyFailureCodes.ValidationErrorQuotaLimit,
                PolicyFailureCodes.ValidationErrorRateLimit,
                PolicyFailureCodes.ValidationErrorQuotaPeriod,
                PolicyFailureCodes.BurstLimitInvalid);
    }
}
