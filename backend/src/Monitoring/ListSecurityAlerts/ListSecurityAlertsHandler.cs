using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.ListSecurityAlerts;

public record ListSecurityAlertsQuery(SecurityEventAlertFilter Filter, int? PageSize, string? Cursor);

public interface IListSecurityAlertsHandler
{
    Task<Result<Page<SecurityAlertView>, Failure>> HandleAsync(
        ListSecurityAlertsQuery query, CancellationToken cancel = default);
}

public class ListSecurityAlertsHandler(ISecurityEventAlertReadRepository repository) : IListSecurityAlertsHandler
{
    public async Task<Result<Page<SecurityAlertView>, Failure>> HandleAsync(
        ListSecurityAlertsQuery query, CancellationToken cancel = default)
    {
        if (query.Filter.Type is { } type && SecurityAlertDefinition.Find(type) is null)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorUnknownType);

        var request = PageRequest.Parse<Guid>(query.PageSize, query.Cursor);
        if (request.IsFailure)
            return request.Error;

        var slice = await repository.ListAsync(query.Filter, request.Value, cancel);

        return request.Value.ToPage(slice, a => new PageCursor<Guid>(a.RaisedAt, a.Id), SecurityAlertView.From);
    }
}
