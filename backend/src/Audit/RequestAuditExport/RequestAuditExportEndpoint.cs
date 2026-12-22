using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ApiKeyManagement.Audit.RequestAuditExport;

public static class RequestAuditExportEndpoint
{
    public record Request(DateTimeOffset? TimeFrom, DateTimeOffset? TimeTo, string? Format);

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
            .RequireAuthorization(policy => policy.RequireRole(AuditRoles.Readers));
    }
}
