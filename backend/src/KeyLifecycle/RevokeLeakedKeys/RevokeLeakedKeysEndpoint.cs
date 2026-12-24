using ApiKeyManagement.SharedWeb;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.RevokeLeakedKeys;

public static class RevokeLeakedKeysEndpoint
{
    public const string Route = "/internal/security/leaked-keys";

    public record Request(string? Prefix, string? ApiKey = null);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            Route,
            async (
                Request request,
                IRevokeLeakedKeysHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new RevokeLeakedKeysCommand(
                    KeyPrefix: request.Prefix,
                    ApiKey: request.ApiKey,
                    RevokedBy: new Actor(ActorType.System, "secret-scanner", "Secret Scanner"));

                var result = await handler.HandleAsync(command, cancel);

                if (result.IsFailure)
                {
                    // RFC 9457 Problem Details; status/title/type mapping is registered via FailureStatusMap (api-spec.md §2.2).
                    return ApiProblem.FromFailure(result.Error, httpContext);
                }

                return Results.Ok(result.Value);
            })
            // Internal service-to-service endpoint (api-spec.md §3.2.9): the scanner authenticates
            // with a LeakReporter token, the same stand-in for mTLS as LockKeyEndpoint (ADR-024).
            .RequireAuthorization(policy => policy.RequireRole(MachineRoles.LeakReporter, MachineRoles.LegacySystem));
    }
}
