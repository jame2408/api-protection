using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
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
        [property: Description("輪替寬限期上限（天），1 到 365"), Required]
        int? MaxGracePeriodDays,
        [property: Description("暫停中租戶的金鑰是否一律拒絕"), Required]
        bool? SuspendedTenantBlocksKeys,
        [property: Description("安全事件保存天數，7 到 365"), Required]
        int? SecurityEventRetentionDays,
        [property: Description("每個登入者每分鐘的管理 API 次數，60 到 10000"), Required]
        int? ManagementRequestsPerMinute,
        [property: Description("每個登入者每分鐘的較重操作次數，5 到 1000"), Required]
        int? HeavyOperationsPerMinute,
        [property: Description("每個來源位址每分鐘的未認證請求次數，10 到 10000"), Required]
        int? AnonymousRequestsPerMinute,
        [property: Description("Production 金鑰最長效期（天）"), Required]
        int? MaxKeyValidityDaysProduction,
        [property: Description("Sandbox 金鑰最長效期（天）"), Required]
        int? MaxKeyValidityDaysSandbox,
        [property: Description("到期前幾天通知，0 到 90，0 為關閉"), Required]
        int? KeyExpiryNoticeDays,
        [property: Description("閒置幾天後通知，7 到 365，0 為關閉"), Required]
        int? UnusedKeyNoticeDays,
        [property: Description("閒置金鑰通知後是否自動暫停"), Required]
        bool? SuspendUnusedKeys,
        [property: Description("查詢時取得的版本，原樣帶回"), Required]
        string? Version,
        [property: Description("稽核紀錄保存天數，365 到 3650"), Required]
        int? AuditRetentionDays,
        [property: Description("縮短稽核保存期限時，帶 true 表示確認刪除舊紀錄")]
        bool? ConfirmAuditDeletion);

    /// <summary>What an unconfirmed reduction of the audit retention would delete.</summary>
    public record AuditDeletionDetails(
        [property: Description("會被刪除的稽核紀錄筆數")] int AffectedAuditEntries,
        [property: Description("true 表示實際筆數比 affectedAuditEntries 多")] bool AffectedAuditEntriesCapped);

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
                "PlatformAdmin", "SecurityAdmin", "TenantAdmin", "Consumer"))
            .AllowAgents()
            .WithName("GetKeyPolicy")
            .WithSummary("查詢金鑰效期上限")
            .WithDescription("各環境的金鑰最長效期（天）。建立金鑰前用它決定 `expiresAt`。")
            .WithTags("金鑰")
            .Produces<KeyPolicyView>()
            .ProducesFailures();

        app.MapGet(
            Route,
            async (IGetSettingsHandler handler, HttpContext httpContext, CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Ok(result.Value);
            })
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin", "SecurityAdmin"))
            .WithName("GetPlatformSettings")
            .WithSummary("查詢平台設定")
            .WithTags("平台設定")
            .Produces<SettingsView>()
            .ProducesFailures();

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
            .RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"))
            .WithName("UpdatePlatformSettings")
            .WithSummary("更新平台設定")
            .WithDescription(
                "整份取代，`version` 要帶讀到的值；期間被別人改過回 409 `CONFLICT`。"
                + "縮短稽核保存期限會刪除舊紀錄：沒帶 `confirmAuditDeletion: true` 時回 409 `AUDIT_RETENTION_SHORTENED`，"
                + "並附 `affectedAuditEntries`（筆數）與 `affectedAuditEntriesCapped`（true 表示實際更多），什麼都不改。")
            .WithTags("平台設定")
            .Produces<SettingsView>()
            .ProducesFailureDetails<AuditDeletionDetails>(
                SettingsFailureCodes.AuditRetentionShortened)
            .ProducesFailures(
                SettingsFailureCodes.ValidationErrorSettingsInvalid,
                SettingsFailureCodes.Conflict,
                SettingsFailureCodes.AuditRetentionShortened);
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
