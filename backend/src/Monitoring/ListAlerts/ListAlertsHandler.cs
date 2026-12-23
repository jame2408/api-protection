using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.ListAlerts;

public class ListAlertsHandler(ISecurityAlertReadRepository repository) : IListAlertsHandler
{
    public async Task<Result<Page<AlertView>, Failure>> HandleAsync(
        ListAlertsQuery query, CancellationToken cancel = default)
    {
        var request = PageRequest.Parse<Guid>(query.PageSize, query.Cursor);
        if (request.IsFailure)
            return request.Error;

        var slice = await repository.ListAsync(query.Filter, request.Value, cancel);

        return request.Value.ToPage(
            slice, r => new PageCursor<Guid>(r.Alert.DetectedAt, r.Alert.Id), AlertView.From);
    }
}
