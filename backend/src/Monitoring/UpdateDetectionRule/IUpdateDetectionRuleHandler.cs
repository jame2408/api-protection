using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.UpdateDetectionRule;

public interface IUpdateDetectionRuleHandler
{
    Task<Result<DetectionRuleView, Failure>> HandleAsync(
        UpdateDetectionRuleCommand command, CancellationToken cancel = default);
}
