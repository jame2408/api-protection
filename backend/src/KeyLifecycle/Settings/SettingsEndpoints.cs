using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.KeyLifecycle.Settings;

public static class SettingsEndpoints
{
    public const string Route = "/api/v1/admin/settings";

    public record UpdateRequest(
        int? MaxGracePeriodDays,
        bool? SuspendedTenantBlocksKeys,
        int? SecurityEventRetentionDays,
        int? ManagementRequestsPerMinute,
        int? HeavyOperationsPerMinute,
        int? AnonymousRequestsPerMinute,
        int? MaxKeyValidityDaysProduction,
        int? MaxKeyValidityDaysSandbox,
        int? KeyExpiryNoticeDays,
        int? UnusedKeyNoticeDays,
        bool? SuspendUnusedKeys,
        string? Version,
        int? AuditRetentionDays,
        bool? ConfirmAuditDeletion);

    public static void Map(IEndpointRouteBuilder app)
    {
        // 建立金鑰的人要看得到上限，但不該看到其他平台設定。
        app.MapGet(
            "/api/v1/key-policy",
            async (IGetKeyPolicyHandler handler, HttpContext httpContext, CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole(
                "PlatformAdmin", "SecurityAdmin", "TenantAdmin", "Consumer"));

        app.MapGet(
            Route,
            async (IGetSettingsHandler handler, HttpContext httpContext, CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin", "SecurityAdmin"));

        app.MapPut(
            Route,
            async (
                UpdateRequest request,
                IUpdateSettingsHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new UpdateSettingsCommand(
                    request.MaxGracePeriodDays,
                    request.SuspendedTenantBlocksKeys,
                    request.SecurityEventRetentionDays,
                    request.ManagementRequestsPerMinute,
                    request.HeavyOperationsPerMinute,
                    request.AnonymousRequestsPerMinute,
                    request.MaxKeyValidityDaysProduction,
                    request.MaxKeyValidityDaysSandbox,
                    request.KeyExpiryNoticeDays,
                    request.UnusedKeyNoticeDays,
                    request.SuspendUnusedKeys,
                    request.Version,
                    Actor.FromClaims(httpContext.User),
                    request.AuditRetentionDays,
                    request.ConfirmAuditDeletion);

                var result = await handler.HandleAsync(command, cancel);

                if (result.IsFailure)
                    return ApiProblem.FromFailure(result.Error, httpContext);

                return result.Value.Unconfirmed is { } impact
                    ? Unconfirmed(impact, httpContext)
                    : Results.Ok(result.Value.Saved);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"));
    }

    private static IResult Unconfirmed(AuditDeletionImpact impact, HttpContext httpContext)
        => ApiProblem.FromFailure(
            FailureProvider.CreateFailure(SettingsFailureCodes.AuditRetentionShortened), httpContext,
            new Dictionary<string, object?>
            {
                ["affectedAuditEntries"] = impact.Entries,
                ["affectedAuditEntriesCapped"] = impact.Capped,
            });
}
