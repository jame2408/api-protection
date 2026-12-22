using System.Text.Json;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.EvaluateDetectionRules;

/// <summary>One detection round: every rule against every key with activity in its window.</summary>
public class EvaluateDetectionRulesHandler(
    IDetectionRuleRepository ruleRepository,
    ISecurityAlertRepository alertRepository,
    IUsageMetricsStore metricsStore,
    IKeyLockService keyLockService,
    TimeProvider clock
) : IEvaluateDetectionRulesHandler
{
    public async Task<Result<EvaluateDetectionRulesResponse, Failure>> HandleAsync(
        CancellationToken cancel = default)
    {
        var now = clock.GetUtcNow();
        var raised = 0;

        foreach (var rule in await ruleRepository.GetAllAsync(cancel))
        {
            var from = now - rule.Condition.Window;
            foreach (var keyId in await metricsStore.GetActiveKeyIdsAsync(from, cancel))
            {
                var samples = await metricsStore.GetSamplesAsync(keyId, from, now, cancel);
                if (samples.Count == 0
                    || rule.Condition.Threshold.Value is not { } threshold
                    || UsageMetrics.Measure(rule.Condition, samples) is not { } actual
                    || !rule.Condition.IsExceeded(actual, threshold))
                {
                    continue;
                }

                var details = new AlertDetails(
                    RuleWire.NameOf(RuleWire.Metrics, rule.Condition.Metric), threshold, actual,
                    rule.Condition.Window);
                var alert = SecurityAlert.Detect(rule, samples[^1].TenantId, keyId, details, now);

                // Alert 先落庫：後續動作失敗也不能讓偵測結果消失。
                alertRepository.Add(alert);
                await alertRepository.SaveChangesAsync(cancel);
                raised++;

                if (rule.Action == RuleAction.Lock)
                    await keyLockService.LockAsync(LockRequestFor(rule, alert), cancel);
            }
        }

        return new EvaluateDetectionRulesResponse(raised);
    }

    private static KeyLockRequest LockRequestFor(DetectionRule rule, SecurityAlert alert) => new(
        alert.TenantId,
        alert.KeyId,
        rule.Id.ToString(),
        alert.Severity.ToString(),
        $"Detection rule '{rule.Name}' triggered",
        alert.DetectedAt,
        JsonSerializer.SerializeToElement(
            new
            {
                alertId = alert.Id,
                metric = alert.Details.Metric,
                threshold = alert.Details.Threshold,
                actual = alert.Details.Actual,
                window = RuleWire.Format(alert.Details.Window),
            },
            JsonSerializerOptions.Web));
}
