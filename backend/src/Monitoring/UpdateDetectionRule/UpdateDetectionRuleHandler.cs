using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.UpdateDetectionRule;

public class UpdateDetectionRuleHandler(IDetectionRuleRepository repository, TimeProvider clock) : IUpdateDetectionRuleHandler
{
    public async Task<Result<DetectionRuleView, Failure>> HandleAsync(
        UpdateDetectionRuleCommand command, CancellationToken cancel = default)
    {
        var rule = await repository.GetByIdAsync(command.RuleId, cancel);
        if (rule is null)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.NotFound);

        if (command is { Condition: null, Action: null, Cooldown: null })
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorNoUpdateFields);

        RuleCondition? condition = null;
        if (command.Condition is not null)
        {
            var parsed = RuleCondition.Create(command.Condition);
            if (parsed.IsFailure)
                return parsed.Error;

            condition = parsed.Value;
        }

        RuleAction? action = null;
        if (command.Action is not null)
        {
            var parsed = RuleWire.ParseAction(command.Action);
            if (parsed.IsFailure)
                return parsed.Error;

            action = parsed.Value;
        }

        TimeSpan? cooldown = null;
        if (command.Cooldown is not null)
        {
            var parsed = RuleWire.ParseCooldown(command.Cooldown);
            if (parsed.IsFailure)
                return parsed.Error;

            cooldown = parsed.Value;
        }

        rule.Update(condition, action, cooldown, clock.GetUtcNow());
        await repository.SaveChangesAsync(cancel);

        return DetectionRuleView.From(rule);
    }
}
