using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.ListRules;

public class ListRulesHandler(IDetectionRuleReadRepository repository) : IListRulesHandler
{
    public async Task<Result<Page<DetectionRuleView>, Failure>> HandleAsync(
        ListRulesQuery query, CancellationToken cancel = default)
    {
        var request = PageRequest.Parse<Guid>(query.PageSize, query.Cursor);
        if (request.IsFailure)
            return request.Error;

        var slice = await repository.ListAsync(query.IsActive, request.Value, cancel);

        return request.Value.ToPage(
            slice, r => new PageCursor<Guid>(r.CreatedAt, r.Id), DetectionRuleView.From);
    }
}
