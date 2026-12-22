using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.CreateDetectionRule;

public class CreateDetectionRuleHandler(
    IDetectionRuleRepository repository,
    TimeProvider clock
) : ICreateDetectionRuleHandler
{
    public async Task<Result<DetectionRuleView, Failure>> HandleAsync(
        CreateDetectionRuleCommand command, CancellationToken cancel = default)
    {
        var condition = RuleCondition.Create(command.Condition!);
        if (condition.IsFailure)
            return condition.Error;

        var rule = DetectionRule.Create(
            command.Name!,
            condition.Value,
            RuleWire.Actions[command.Action!],
            RuleWire.ParseDuration(command.Cooldown)!.Value,
            clock.GetUtcNow());

        repository.Add(rule);
        await repository.SaveChangesAsync(cancel);

        return DetectionRuleView.From(rule);
    }
}
