using ApiKeyManagement.Monitoring;
using ApiKeyManagement.Monitoring.Domain;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Condition validation cases that no .feature scenario exercises.</summary>
public class RuleConditionTests
{
    private static readonly ThresholdInput Static = new("static", 1, null, null);

    [Theory]
    [InlineData("AUTH_FAILURE_COUNT", "PT24H", "GTE", "static", 0d, null, null)]
    [InlineData("REQUEST_RATE", "PT10M", "GT", "baseline", null, 3d, "P95")]
    [InlineData("REQUEST_RATE", "PT10M", "GT", "baseline", null, 0.5d, "AVG")]
    public void Create_WithAValidCondition_Succeeds(
        string metric, string window, string @operator, string type, double? value, double? multiplier,
        string? baseline)
    {
        var input = new RuleConditionInput(
            metric, window, @operator, new ThresholdInput(type, value, multiplier, baseline));

        RuleCondition.Create(input).IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData(null, "PT5M", "GT")]
    [InlineData("AUTH_FAILURE_COUNT", null, "GT")]
    [InlineData("AUTH_FAILURE_COUNT", "5min", "GT")]
    [InlineData("AUTH_FAILURE_COUNT", "PT0S", "GT")]
    [InlineData("AUTH_FAILURE_COUNT", "PT24H1S", "GT")]
    [InlineData("AUTH_FAILURE_COUNT", "P99999999999D", "GT")]
    [InlineData("AUTH_FAILURE_COUNT", "PT5M", "LT")]
    [InlineData("AUTH_FAILURE_COUNT", "PT5M", null)]
    public void Create_WithAnInvalidField_IsRejected(string? metric, string? window, string? @operator)
        => AssertInvalid(new RuleConditionInput(metric, window, @operator, Static));

    [Theory]
    [InlineData("AUTH_FAILURE_COUNT", null, 1d, null, null)]
    [InlineData("AUTH_FAILURE_COUNT", "dynamic", 1d, null, null)]
    [InlineData("AUTH_FAILURE_COUNT", "static", null, null, null)]
    [InlineData("AUTH_FAILURE_COUNT", "static", -1d, null, null)]
    [InlineData("REQUEST_RATE", "baseline", null, null, "P95")]
    [InlineData("REQUEST_RATE", "baseline", null, 0d, "P95")]
    [InlineData("REQUEST_RATE", "baseline", null, 3d, "P99")]
    [InlineData("REQUEST_RATE", "baseline", null, 3d, null)]
    [InlineData("AUTH_FAILURE_COUNT", "baseline", null, 3d, "P95")]
    public void Create_WithAnInvalidThreshold_IsRejected(
        string metric, string? type, double? value, double? multiplier, string? baseline)
        => AssertInvalid(new RuleConditionInput(
            metric, "PT5M", "GT", new ThresholdInput(type, value, multiplier, baseline)));

    [Fact]
    public void Create_WithoutConditionOrThreshold_IsRejected()
    {
        AssertInvalid(null);
        AssertInvalid(new RuleConditionInput("AUTH_FAILURE_COUNT", "PT5M", "GT", null));
    }

    [Theory]
    [InlineData("Throttle")]
    [InlineData("lock")]
    [InlineData(null)]
    public void ParseAction_WithAnUnsupportedAction_IsRejected(string? action)
        => RuleWire.ParseAction(action).Error.Code.Should().Be(MonitoringFailureCodes.ValidationErrorActionInvalid);

    private static void AssertInvalid(RuleConditionInput? input)
        => RuleCondition.Create(input).Error.Code.Should().Be(MonitoringFailureCodes.ValidationErrorConditionInvalid);
}
