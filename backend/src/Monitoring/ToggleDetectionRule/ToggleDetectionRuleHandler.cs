using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.ToggleDetectionRule;

public class ToggleDetectionRuleHandler(IDetectionRuleRepository repository) : IToggleDetectionRuleHandler
{
    public async Task<Result<ToggleDetectionRuleResponse, Failure>> HandleAsync(
        ToggleDetectionRuleCommand command, CancellationToken cancel = default)
    {
        if (command.IsActive is not { } isActive)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorIsActiveRequired);

        var rule = await repository.GetByIdAsync(command.RuleId, cancel);
        rule!.SetActive(isActive);
        await repository.SaveChangesAsync(cancel);

        return new ToggleDetectionRuleResponse(rule.Id, rule.Name, rule.IsActive);
    }
}
