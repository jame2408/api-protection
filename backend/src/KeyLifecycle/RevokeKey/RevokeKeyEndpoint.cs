using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.RevokeKey;

public static class RevokeKeyEndpoint
{
    public const string Route = "/api/v1/tenants/{tenantId}/keys/{keyId}/revoke";

    public record Request(
        [property: Description("撤銷原因"), MaxLength(1000)]
        string Reason);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            Route,
            async (
                string tenantId,
                Guid keyId,
                Request request,
                IRevokeKeyHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new RevokeKeyCommand(
                    TenantId: tenantId,
                    KeyId: keyId,
                    Reason: request.Reason,
                    RevokedBy: Actor.FromClaims(httpContext.User));

                var result = await handler.HandleAsync(command, cancel);

                if (result.IsFailure)
                {
                    // RFC 9457 Problem Details; status/title/type mapping is registered via FailureStatusMap (api-spec.md §2.2).
                    return ApiProblem.FromFailure(result.Error, httpContext);
                }

                return Results.Ok(result.Value);
            })
            // api-spec.md §3.2.8: Consumer 不在撤銷名單內。
            .RequireAuthorization(policy => policy.RequireRole("SecurityAdmin", "TenantAdmin", "PlatformAdmin"))
            .AllowAgents()
            .WithName("RevokeKey")
            .WithSummary("撤銷金鑰")
            .WithDescription("永久停用金鑰，不能復原。")
            .WithTags("金鑰")
            .Produces<RevokeKeyResponse>()
            .ProducesFailures(
                ApiKeyFailureCodes.AgentSandboxOnly,
                RevokeKeyFailureCodes.KeyNotFound,
                RevokeKeyFailureCodes.ValidationErrorReasonEmpty,
                RevokeKeyFailureCodes.ValidationErrorReasonTooLong,
                RevokeKeyFailureCodes.KeyInTerminalState);
    }
}
