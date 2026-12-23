using ApiKeyManagement.SharedKernel.Application;

namespace ApiKeyManagement.Monitoring.Domain;

public sealed record AlertListFilter(string TenantId, AlertStatus? Status, Severity? Severity, Guid? KeyId);

public sealed record AlertWithRule(SecurityAlert Alert, string RuleName);

public interface ISecurityAlertReadRepository
{
    Task<PageSlice<AlertWithRule>> ListAsync(
        AlertListFilter filter, PageRequest<Guid> page, CancellationToken cancel = default);
}
