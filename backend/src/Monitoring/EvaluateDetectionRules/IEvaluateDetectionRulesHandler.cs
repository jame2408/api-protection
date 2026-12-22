using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.EvaluateDetectionRules;

public interface IEvaluateDetectionRulesHandler
{
    Task<Result<EvaluateDetectionRulesResponse, Failure>> HandleAsync(CancellationToken cancel = default);
}
