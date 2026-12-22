using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.ToggleDetectionRule;

public interface IToggleDetectionRuleHandler
{
    Task<Result<ToggleDetectionRuleResponse, Failure>> HandleAsync(
        ToggleDetectionRuleCommand command, CancellationToken cancel = default);
}
