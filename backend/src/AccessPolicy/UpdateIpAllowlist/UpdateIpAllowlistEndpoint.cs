using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.AccessPolicy.UpdateIpAllowlist;

public static class UpdateIpAllowlistEndpoint
{
    public const string Route = "/api/v1/tenants/{tenantId}/keys/{keyId}/policy/ip-allowlist";

    public record Request(
        [property: Description("單一 IP 或 CIDR（須寫網路位址）；IPv4 前綴 /8 到 /32，IPv6 /16 到 /128，不收 IPv4-mapped IPv6。空陣列移除限制")]
        [property: MaxLength(500)]
        IReadOnlyList<string> IpAllowlist);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPut(
            Route,
            async (
                string tenantId,
                Guid keyId,
                Request request,
                IUpdateIpAllowlistHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new UpdateIpAllowlistCommand(
                    tenantId,
                    keyId,
                    request.IpAllowlist,
                    httpContext.User.RestrictedConsumerId());

                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("TenantAdmin", "Consumer", "PlatformAdmin"))
            .WithName("UpdateKeyIpAllowlist")
            .WithSummary("更新金鑰的 IP 白名單")
            .WithDescription("整份取代。已撤銷或到期的金鑰不能改。Consumer 只能改自己的金鑰。")
            .WithTags("存取策略")
            .Produces<UpdateIpAllowlistResponse>()
            .ProducesFailures(
                PolicyFailureCodes.PolicyNotFound,
                PolicyFailureCodes.Forbidden,
                PolicyFailureCodes.KeyInTerminalState,
                PolicyFailureCodes.ValidationErrorIpAllowlistRequired,
                PolicyFailureCodes.ValidationErrorIpAllowlistTooMany,
                PolicyFailureCodes.ValidationErrorCidrInvalid,
                PolicyFailureCodes.WildcardCidrForbidden);
    }
}
