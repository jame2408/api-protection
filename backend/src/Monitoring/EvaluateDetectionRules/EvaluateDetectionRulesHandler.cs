using System.Text.Json;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Monitoring.EvaluateDetectionRules;

/// <summary>One detection round: every rule against every key with activity in its window.</summary>
public class EvaluateDetectionRulesHandler(
    IDetectionRuleRepository ruleRepository,
    ISecurityAlertRepository alertRepository,
    IUsageMetricsStore metricsStore,
    IUsageBaselineRepository baselineRepository,
    IGeoIpResolver geoIpResolver,
    IKeyLockService keyLockService,
    INotificationSender notificationSender,
    ILockRequestDeadLetterRepository deadLetterRepository,
    IOptions<DetectionOptions> options,
    TimeProvider clock
) : IEvaluateDetectionRulesHandler
{
    public async Task<Result<EvaluateDetectionRulesResponse, Failure>> HandleAsync(
        CancellationToken cancel = default)
    {
        var now = clock.GetUtcNow();
        var raised = 0;

        foreach (var rule in await ruleRepository.GetActiveAsync(cancel))
        {
            var from = now - rule.Condition.Window;
            foreach (var keyId in await metricsStore.GetActiveKeyIdsAsync(from, cancel))
            {
                var samples = await metricsStore.GetSamplesAsync(keyId, from, now, cancel);
                if (samples.Count == 0
                    || await ThresholdForAsync(rule.Condition.Threshold, keyId, cancel) is not { } threshold)
                {
                    continue;
                }

                var travel = rule.Condition.Metric == MetricType.GeoDistance
                    ? ImpossibleTravel.Farthest(samples, geoIpResolver)
                    : null;
                var measured = travel?.DistanceKm ?? UsageMetrics.Measure(rule.Condition, samples);
                if (measured is not { } actual
                    || !rule.Condition.IsExceeded(actual, threshold)
                    || await alertRepository.ExistsSinceAsync(rule.Id, keyId, now - rule.Cooldown, cancel))
                {
                    continue;
                }

                var details = new AlertDetails(
                    RuleWire.NameOf(RuleWire.Metrics, rule.Condition.Metric), threshold, actual,
                    rule.Condition.Window);
                var alert = SecurityAlert.Detect(rule, samples[^1].TenantId, keyId, details, now, travel);

                var intent = rule.Action == RuleAction.Lock
                    ? LockRequestDeadLetter.From(LockRequestFor(rule, alert), now)
                    : null;

                // Alert 與待鎖定意圖同一交易落庫（repository 共用同一個工作單元）：行程在鎖定前中止時，
                // cooldown 會讓這把金鑰整段期間不再被評估，只能靠這筆意圖補鎖。
                alertRepository.Add(alert);
                if (intent is not null)
                    deadLetterRepository.Add(intent);
                await alertRepository.SaveChangesAsync(cancel);
                raised++;

                if (intent is not null)
                    await LockWithRetryAsync(intent, cancel);
                else
                    await notificationSender.SendAsync(NotificationFor(rule, alert), cancel);
            }
        }

        return new EvaluateDetectionRulesResponse(raised);
    }

    private async Task LockWithRetryAsync(LockRequestDeadLetter intent, CancellationToken cancel)
    {
        var settings = options.Value;
        var request = intent.ToRequest();
        var result = await keyLockService.LockAsync(request, cancel);
        for (var retry = 1; result.IsFailure && retry <= settings.LockRetries; retry++)
        {
            // 退避用真實時間；注入的時鐘在測試中是凍結的。
            await Task.Delay(settings.DelayBeforeRetry(retry), cancel);
            result = await keyLockService.LockAsync(request, cancel);
        }

        if (result.IsSuccess)
        {
            // Critical 通知送不出去就保留意圖，由重試工作再送。
            if (result.Value == KeyLockOutcome.KeyRotating
                && !await notificationSender.SendAsync(LockNotifications.KeyRotating(request), cancel))
            {
                return;
            }

            await deadLetterRepository.RemoveAsync(intent, cancel);
            if (result.Value == KeyLockOutcome.KeyNotFound)
                await notificationSender.SendAsync(LockNotifications.TargetNotFound(request), cancel);

            return;
        }

        if (await notificationSender.SendAsync(LockNotifications.RetriesExhausted(request), cancel))
            intent.Escalate(clock.GetUtcNow());
        else
            intent.AwaitEscalation(settings.LockRetries, clock.GetUtcNow());

        await deadLetterRepository.SaveAsync(intent, cancel);
    }

    /// <returns>Null when a baseline rule has no baseline to compare against yet.</returns>
    private async Task<double?> ThresholdForAsync(RuleThreshold threshold, Guid keyId, CancellationToken cancel)
    {
        if (threshold.Type == ThresholdType.Static)
            return threshold.Value;

        var baseline = await baselineRepository.GetAsync(keyId, cancel);
        return baseline?.RateOf(threshold.Baseline!.Value) * threshold.Multiplier;
    }

    private static Notification NotificationFor(DetectionRule rule, SecurityAlert alert) => new(
        alert.TenantId,
        $"Anomaly detected: {rule.Name}",
        $"Key {alert.KeyId} reached {alert.Details.Actual:0.##} on {alert.Details.Metric} "
        + $"(threshold {alert.Details.Threshold:0.##}).",
        new Dictionary<string, string>
        {
            ["alertId"] = alert.Id.ToString(),
            ["keyId"] = alert.KeyId.ToString(),
            ["severity"] = alert.Severity.ToString(),
            ["recipientRole"] = "SecurityAdmin",
        });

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
