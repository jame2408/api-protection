using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.ListRules;

public interface IListRulesHandler
{
    Task<Result<Page<DetectionRuleView>, Failure>> HandleAsync(
        ListRulesQuery query, CancellationToken cancel = default);
}
