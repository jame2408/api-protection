using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.ListAlerts;

public interface IListAlertsHandler
{
    Task<Result<Page<AlertView>, Failure>> HandleAsync(ListAlertsQuery query, CancellationToken cancel = default);
}
