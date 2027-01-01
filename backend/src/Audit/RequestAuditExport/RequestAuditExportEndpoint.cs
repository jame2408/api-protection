using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Audit.RequestAuditExport;

public static class RequestAuditExportEndpoint
{
    public record Request(
        [property: Description("起始時間"), Required]
        DateTimeOffset? TimeFrom,
        [property: Description("結束時間，不得早於 timeFrom"), Required]
        DateTimeOffset? TimeTo,
        [property: Description("檔案格式，區分大小寫"), Required, AllowedValues("JSON", "CSV")]
        string? Format);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(
            "/api/v1/tenants/{tenantId}/audit-logs/export",
            async (
                string tenantId,
                Request request,
                IRequestAuditExportHandler handler,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var command = new RequestAuditExportCommand(
                    tenantId, request.TimeFrom, request.TimeTo, request.Format,
                    Actor.FromClaims(httpContext.User).Id);
                var result = await handler.HandleAsync(command, cancel);

                return result.IsFailure
                    ? ApiProblem.FromFailure(result.Error, httpContext)
                    : Results.Json(result.Value, statusCode: StatusCodes.Status202Accepted);
            })
            .RequireAuthorization(policy => policy.RequireRole(AuditRoles.Readers))
            .WithName("RequestAuditExport")
            .WithSummary("申請匯出稽核紀錄")
            .WithDescription(
                "非同步產生檔案，完成後發通知，也可用 `exportId` 查進度。每個租戶同時最多 3 個處理中的匯出；"
                + "單一匯出超過 100,000 筆會失敗，請縮小時間範圍。")
            .WithTags("稽核紀錄")
            .Produces<RequestAuditExportResponse>(StatusCodes.Status202Accepted)
            .ProducesFailures(
                RequestAuditExportFailureCodes.ValidationErrorTimeRangeRequired,
                RequestAuditExportFailureCodes.ValidationErrorTimeRangeInvalid,
                RequestAuditExportFailureCodes.ValidationErrorFormatUnsupported,
                RequestAuditExportFailureCodes.ExportLimitExceeded);
    }
}
