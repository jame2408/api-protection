using ApiKeyManagement.SharedKernel.Application;

namespace ApiKeyManagement.Monitoring.Domain;

public sealed record SecurityEventAlertFilter(AlertStatus? Status, string? Type);

public interface ISecurityEventAlertReadRepository
{
    /// <summary>Newest first by when the alert was raised.</summary>
    Task<PageSlice<SecurityEventAlert>> ListAsync(
        SecurityEventAlertFilter filter, PageRequest<Guid> page, CancellationToken cancel = default);
}
