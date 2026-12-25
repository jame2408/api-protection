using ApiKeyManagement.Monitoring;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.ToggleDetectionRule;
using ApiKeyManagement.Monitoring.UpdateDetectionRule;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Partial-update cases that no .feature scenario exercises.</summary>
public class UpdateDetectionRuleHandlerTests
{
    private readonly SingleRuleRepository _repository = new();

    [Fact]
    public async Task ActionAndCooldown_CanBeChangedWithoutTheCondition()
    {
        var before = _repository.Rule.Condition;

        var result = await HandleAsync(action: "Notify", cooldown: "PT1H");

        result.IsSuccess.Should().BeTrue();
        _repository.Rule.Action.Should().Be(RuleAction.Notify);
        _repository.Rule.Cooldown.Should().Be(TimeSpan.FromHours(1));
        _repository.Rule.Condition.Should().Be(before);
    }

    [Theory]
    [InlineData("Throttle", null, MonitoringFailureCodes.ValidationErrorActionInvalid)]
    [InlineData(null, "PT0S", MonitoringFailureCodes.ValidationErrorCooldownNotPositive)]
    public async Task AnInvalidField_IsRejectedWithoutSaving(string? action, string? cooldown, string errorCode)
    {
        var result = await HandleAsync(action, cooldown);

        result.Error.Code.Should().Be(errorCode);
        _repository.Saved.Should().BeFalse();
    }

    [Fact]
    public async Task Toggle_WithoutIsActive_IsRejected()
    {
        var result = await new ToggleDetectionRuleHandler(_repository, TimeProvider.System).HandleAsync(
            new ToggleDetectionRuleCommand(_repository.Rule.Id, null));

        result.Error.Code.Should().Be(MonitoringFailureCodes.ValidationErrorIsActiveRequired);
        _repository.Saved.Should().BeFalse();
    }

    private Task<SharedKernel.Domain.Result<DetectionRuleView, SharedKernel.Domain.Failure>> HandleAsync(
        string? action, string? cooldown)
        => new UpdateDetectionRuleHandler(_repository, TimeProvider.System).HandleAsync(
            new UpdateDetectionRuleCommand(_repository.Rule.Id, null, action, cooldown));

    private sealed class SingleRuleRepository : IDetectionRuleRepository
    {
        public DetectionRule Rule { get; } = DetectionRule.Create(
            "rule",
            new RuleCondition(
                MetricType.AuthFailureCount, TimeSpan.FromMinutes(1), RuleOperator.Gt,
                new RuleThreshold(ThresholdType.Static, 1)),
            RuleAction.Lock,
            TimeSpan.FromMinutes(1),
            DateTimeOffset.UnixEpoch);

        public bool Saved { get; private set; }

        public void Add(DetectionRule rule) => throw new NotSupportedException();

        public Task<DetectionRule?> GetByIdAsync(Guid ruleId, CancellationToken cancel = default)
            => Task.FromResult<DetectionRule?>(ruleId == Rule.Id ? Rule : null);

        public Task<IReadOnlyList<DetectionRule>> GetActiveAsync(CancellationToken cancel = default)
            => throw new NotSupportedException();

        public Task<bool> ExistsByNameAsync(string name, CancellationToken cancel = default)
            => Task.FromResult(false);

        public Task SaveChangesAsync(CancellationToken cancel = default)
        {
            Saved = true;
            return Task.CompletedTask;
        }
    }
}
