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

                // Alert 先落庫：後續動作失敗也不能讓偵測結果消失。
                alertRepository.Add(alert);
                await alertRepository.SaveChangesAsync(cancel);
                raised++;

                if (rule.Action == RuleAction.Lock)
                    await LockWithRetryAsync(LockRequestFor(rule, alert), cancel);
                else
                    await notificationSender.SendAsync(NotificationFor(rule, alert), cancel);
            }
        }

        return new EvaluateDetectionRulesResponse(raised);
    }

    private async Task LockWithRetryAsync(KeyLockRequest request, CancellationToken cancel)
    {
        var settings = options.Value;
        var result = await keyLockService.LockAsync(request, cancel);
        for (var retry = 1; result.IsFailure && retry <= settings.LockRetries; retry++)
        {
            // 退避用真實時間；注入的時鐘在測試中是凍結的。
            await Task.Delay(settings.DelayBeforeRetry(retry), cancel);
            result = await keyLockService.LockAsync(request, cancel);
        }

        if (result.IsSuccess)
        {
            if (result.Value == KeyLockOutcome.KeyNotFound)
            {
                await NotifyLockProblemAsync(
                    request, "Medium", "Lock target not found", "The key to lock does not exist.", cancel);
            }

            return;
        }

        var deadLetter = LockRequestDeadLetter.From(request, clock.GetUtcNow());
        deadLetterRepository.Add(deadLetter);
        await deadLetterRepository.SaveAsync(deadLetter, cancel);
        await NotifyLockProblemAsync(
            request, "Critical", "Automatic key lock failed",
            "The key is still usable; the lock is queued for retry.", cancel);
    }

    private Task NotifyLockProblemAsync(
        KeyLockRequest request, string severity, string subject, string message, CancellationToken cancel)
        => notificationSender.SendAsync(
            new Notification(
                request.TenantId,
                subject,
                $"Key {request.KeyId}: {message}",
                new Dictionary<string, string>
                {
                    ["keyId"] = request.KeyId.ToString(),
                    ["severity"] = severity,
                    ["recipientRole"] = "SecurityAdmin",
                }),
            cancel);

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
