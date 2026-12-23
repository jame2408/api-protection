using System.Text;
using ApiKeyManagement.Audit.Domain;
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

                return Results.Stream(
                    async body =>
                    {
                        // 以小緩衝區邊轉碼邊送，不為每段另配一份 byte[]。
                        await using var writer = new StreamWriter(body, new UTF8Encoding(false), leaveOpen: true);
                        await foreach (var chunk in content.WithCancellation(cancel))
                            await writer.WriteAsync(chunk.AsMemory(), cancel);
                    },
                    contentType,
                    $"audit-{export.ExportId}.{extension}");
            })
            .RequireAuthorization(policy => policy.RequireRole(AuditRoles.Readers));
    }
}
