using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.CreateDetectionRule;

public class CreateDetectionRuleHandler(
    IDetectionRuleRepository repository,
    TimeProvider clock
) : ICreateDetectionRuleHandler
{
    private const int MaxNameLength = 200;

    public async Task<Result<DetectionRuleView, Failure>> HandleAsync(
        CreateDetectionRuleCommand command, CancellationToken cancel = default)
    {
        var name = command.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorNameEmpty);

        if (name.Length > MaxNameLength)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorNameTooLong);

        if (await repository.ExistsByNameAsync(name, cancel))
            return FailureProvider.CreateFailure(MonitoringFailureCodes.RuleNameDuplicate);

        var condition = RuleCondition.Create(command.Condition);
        if (condition.IsFailure)
            return condition.Error;

        var action = RuleWire.ParseAction(command.Action);
        if (action.IsFailure)
            return action.Error;

        var cooldown = RuleWire.ParseCooldown(command.Cooldown);
        if (cooldown.IsFailure)
            return cooldown.Error;

        var rule = DetectionRule.Create(
            name,
            condition.Value,
            action.Value,
            cooldown.Value,
            clock.GetUtcNow());

        repository.Add(rule);
        await repository.SaveChangesAsync(cancel);

        return DetectionRuleView.From(rule);
    }
}
