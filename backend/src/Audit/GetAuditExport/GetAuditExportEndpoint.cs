using System.Text;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Audit.GetAuditExport;

public static class GetAuditExportEndpoint
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/v1/tenants/{tenantId}/audit-logs/exports/{exportId}",
            async (
                string tenantId,
                string exportId,
                IGetAuditExportHandler handler,
                ISecurityEventRecorder events,
                HttpContext httpContext,
                CancellationToken cancel) =>
            {
                var result = await handler.HandleAsync(new GetAuditExportQuery(tenantId, exportId), cancel);
                if (result.IsFailure)
                    return ApiProblem.FromFailure(result.Error, httpContext);

                var export = result.Value;
                if (export.Status == AuditExportStatus.Expired)
                    return Results.Ok(new { export.ExportId, Status = export.Status.ToString() });

                if (export.Status == AuditExportStatus.Failed)
                {
                    return Results.Ok(new
                    {
                        export.ExportId,
                        Status = export.Status.ToString(),
                        export.FailureReason,
                    });
                }

                if (export.Content is not { } content)
                {
                    return Results.Ok(new
                    {
                        export.ExportId,
                        Status = export.Status.ToString(),
                        export.EstimatedCompletionAt,
                    });
                }

                var (contentType, extension) = export.Format == AuditExportFormat.Csv
                    ? ("text/csv; charset=utf-8", "csv")
                    : ("application/json; charset=utf-8", "json");

                // 送出標頭前先取得第一段，資料庫有問題時才回得了 503。
                var pieces = content.GetAsyncEnumerator(cancel);
                await pieces.MoveNextAsync();

                // 只記真的取走檔案的請求，查進度不算。
                events.RecordAuditAccess(httpContext, "export", tenantId);

                return Results.Stream(
                    async body =>
                    {
                        // 以小緩衝區邊轉碼邊送，不為每段另配一份 byte[]。
                        // 中途缺段會丟例外、中斷連線，用戶端不會把不完整的檔案當成完整的。
                        await using var _ = pieces;
                        await using var writer = new StreamWriter(body, new UTF8Encoding(false), leaveOpen: true);
                        do
                            await writer.WriteAsync(pieces.Current.AsMemory(), cancel);
                        while (await pieces.MoveNextAsync());
                    },
                    contentType,
                    $"audit-{export.ExportId}.{extension}");
            })
            .RequireAuthorization(policy => policy.RequireRole(AuditRoles.Readers));
    }
}
