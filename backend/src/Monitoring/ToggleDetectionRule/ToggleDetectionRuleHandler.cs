using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.ToggleDetectionRule;

public class ToggleDetectionRuleHandler(IDetectionRuleRepository repository, TimeProvider clock) : IToggleDetectionRuleHandler
{
    public async Task<Result<ToggleDetectionRuleResponse, Failure>> HandleAsync(
        ToggleDetectionRuleCommand command, CancellationToken cancel = default)
    {
        if (command.IsActive is not { } isActive)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorIsActiveRequired);

        var rule = await repository.GetByIdAsync(command.RuleId, cancel);
        if (rule is null)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.NotFound);

        rule.SetActive(isActive, clock.GetUtcNow());
        await repository.SaveChangesAsync(cancel);

        return new ToggleDetectionRuleResponse(rule.Id, rule.Name, rule.IsActive);
    }
}
