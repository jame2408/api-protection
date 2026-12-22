using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.CreateDetectionRule;

public interface ICreateDetectionRuleHandler
{
    Task<Result<DetectionRuleView, Failure>> HandleAsync(
        CreateDetectionRuleCommand command, CancellationToken cancel = default);
}
