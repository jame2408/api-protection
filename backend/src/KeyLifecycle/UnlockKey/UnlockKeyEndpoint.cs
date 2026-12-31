using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.UnlockKey;

public static class UnlockKeyEndpoint
{
    public const string Route = "/api/v1/tenants/{tenantId}/keys/{keyId}/unlock";

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            Route,
            async (
                string tenantId,
                Guid keyId,
                IUnlockKeyHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new UnlockKeyCommand(
                    TenantId: tenantId,
                    KeyId: keyId,
                    UnlockedBy: Actor.FromClaims(httpContext.User));

                var result = await handler.HandleAsync(command, cancel);

                if (result.IsFailure)
                {
                    // RFC 9457 Problem Details; status/title/type mapping is registered via FailureStatusMap (api-spec.md §2.2).
                    return ApiProblem.FromFailure(result.Error, httpContext);
                }

                return Results.Ok(result.Value);
            })
            // Narrower than ResumeKey, which a TenantAdmin may do: unlocking confirms that a detected
            // threat is over (api-spec.md §3.2.7).
            .RequireAuthorization(policy => policy.RequireRole("SecurityAdmin", "PlatformAdmin"));
    }
}
