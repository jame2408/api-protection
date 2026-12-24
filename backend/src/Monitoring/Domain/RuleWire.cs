using System.Xml;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>Wire names (api-spec.md §3.4). Enum members cannot carry the underscores themselves (CA1707).</summary>
public static class RuleWire
{
    public static readonly IReadOnlyDictionary<string, MetricType> Metrics = new Dictionary<string, MetricType>
    {
        ["AUTH_FAILURE_COUNT"] = MetricType.AuthFailureCount,
        ["AUTH_FAILURE_RATE"] = MetricType.AuthFailureRate,
        ["REQUEST_RATE"] = MetricType.RequestRate,
        ["GEO_DISTANCE"] = MetricType.GeoDistance,
    };

    public static readonly IReadOnlyDictionary<string, RuleOperator> Operators = new Dictionary<string, RuleOperator>
    {
        ["GT"] = RuleOperator.Gt,
        ["GTE"] = RuleOperator.Gte,
    };

    public static readonly IReadOnlyDictionary<string, ThresholdType> ThresholdTypes =
        new Dictionary<string, ThresholdType>
        {
            ["static"] = ThresholdType.Static,
            ["baseline"] = ThresholdType.Baseline,
        };

    public static readonly IReadOnlyDictionary<string, BaselineMetric> Baselines =
        new Dictionary<string, BaselineMetric>
        {
            ["P95"] = BaselineMetric.P95,
            ["AVG"] = BaselineMetric.Avg,
        };

    private static readonly TimeSpan MaxCooldown = TimeSpan.FromDays(30);

    // Throttle 在規格明訂不實作，因此不是合法的 wire 值。
    public static readonly IReadOnlyDictionary<string, RuleAction> Actions = new Dictionary<string, RuleAction>
    {
        ["Lock"] = RuleAction.Lock,
        ["Notify"] = RuleAction.Notify,
    };

    public static Result<RuleAction, Failure> ParseAction(string? value)
    {
        if (!Actions.TryGetValue(value ?? string.Empty, out var action))
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorActionInvalid);

        return action;
    }

    public static Result<TimeSpan, Failure> ParseCooldown(string? value)
    {
        if (ParseDuration(value) is not { } cooldown || cooldown <= TimeSpan.Zero || cooldown > MaxCooldown)
            return FailureProvider.CreateFailure(MonitoringFailureCodes.ValidationErrorCooldownNotPositive);

        return cooldown;
    }

    public static string NameOf<T>(IReadOnlyDictionary<string, T> names, T value) where T : struct, Enum
        => names.First(pair => EqualityComparer<T>.Default.Equals(pair.Value, value)).Key;

    /// <summary>ISO 8601 duration, e.g. PT5M.</summary>
    public static string Format(TimeSpan duration) => XmlConvert.ToString(duration);

    public static TimeSpan? ParseDuration(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        try
        {
            return XmlConvert.ToTimeSpan(value);
        }
        catch (FormatException)
        {
            // 用戶端輸入的格式錯誤是預期情境，轉成驗證失敗。
            return null;
        }
        catch (OverflowException)
        {
            return null;
        }
    }
}
