using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedWeb;
using Microsoft.AspNetCore.Http;

namespace ApiKeyManagement.Audit;

internal static class AuditAccessEvents
{
    /// <param name="tenantId">Whose records were read; null when they are not one tenant's.</param>
    public static void RecordAuditAccess(
        this ISecurityEventRecorder events, HttpContext http, string reason, string? tenantId = null)
    {
        var accessed = HttpSecurityEvents.From(http, SecurityEventTypes.AuditAccessed, reason);
        events.Record(accessed with { TargetTenantId = tenantId == accessed.TenantId ? null : tenantId });
    }
}
