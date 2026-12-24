using System.Runtime.CompilerServices;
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
    private const int KeysPerRead = 500;

    private sealed record Measurement(Guid KeyId, double Actual, TravelEvidence? Travel = null);

    private sealed record Exceeded(Guid KeyId, double Actual, double Threshold, TravelEvidence? Travel);

    public async Task<Result<EvaluateDetectionRulesResponse, Failure>> HandleAsync(
        CancellationToken cancel = default)
    {
        var now = clock.GetUtcNow();
        var raised = 0;

        var errors = new List<Exception>();

        foreach (var rule in await ruleRepository.GetActiveAsync(cancel))
        {
            try
            {
                var from = now - rule.Condition.Window;
                await foreach (var (keyId, actual, threshold, travel) in FindExceededAsync(
                    rule.Condition, from, now, cancel))
                {
                    if (await alertRepository.ExistsSinceAsync(rule.Id, keyId, now - rule.Cooldown, cancel)
                        || await metricsStore.FindTenantIdAsync(keyId, cancel) is not { } tenantId)
                    {
                        continue;
                    }

                    var details = new AlertDetails(
                        RuleWire.NameOf(RuleWire.Metrics, rule.Condition.Metric), threshold, actual,
                        rule.Condition.Window);
                    var alert = SecurityAlert.Detect(rule, tenantId, keyId, details, now, travel);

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
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 一條規則算不出來不能讓其他規則停擺；未存檔的半套變更丟掉，免得下一條跟著寫入。
                errors.Add(ex);
                alertRepository.DiscardChanges();
            }
        }

        return new EvaluateDetectionRulesResponse(raised) { Errors = errors };
    }

    private async IAsyncEnumerable<Exceeded> FindExceededAsync(
        RuleCondition condition, DateTimeOffset from, DateTimeOffset now,
        [EnumeratorCancellation] CancellationToken cancel)
    {
        await foreach (var page in metricsStore.ReadActiveKeyIdsAsync(from, cancel).Chunk(KeysPerRead))
        {
            Guid[] chunk = [.. page.Distinct()];
            var thresholds = await ThresholdsForAsync(condition.Threshold, chunk, cancel);
            foreach (var measured in await MeasureAsync(condition, chunk, from, now, cancel))
            {
                if (thresholds.TryGetValue(measured.KeyId, out var threshold)
                    && condition.IsExceeded(measured.Actual, threshold))
                {
                    yield return new(measured.KeyId, measured.Actual, threshold, measured.Travel);
                }
            }
        }
    }

    private async Task<IReadOnlyList<Measurement>> MeasureAsync(
        RuleCondition condition, Guid[] keyIds, DateTimeOffset from, DateTimeOffset now, CancellationToken cancel)
    {
        var measurements = new List<Measurement>();
        if (condition.Metric != MetricType.GeoDistance)
        {
            // 每輪都看全部活躍金鑰，流量大時逐筆讀回會把整個行程的 CPU 額度用光；只要次數。
            foreach (var counts in await metricsStore.CountAsync(keyIds, from, now, cancel))
            {
                if (counts.Total > 0 && UsageMetrics.Measure(condition, counts) is { } actual)
                    measurements.Add(new(counts.KeyId, actual));
            }

            return measurements;
        }

        // 距離取決於先後順序與來源 IP，非讀明細不可。
        foreach (var keyId in keyIds)
        {
            var samples = metricsStore.ReadSamplesAsync(keyId, from, now, cancel);
            if (await ImpossibleTravel.FarthestAsync(samples, geoIpResolver, cancel) is { } travel)
                measurements.Add(new(keyId, travel.DistanceKm, travel));
        }

        return measurements;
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

    /// <returns>Without the keys a baseline rule has nothing to compare against yet.</returns>
    private async Task<IReadOnlyDictionary<Guid, double>> ThresholdsForAsync(
        RuleThreshold threshold, Guid[] keyIds, CancellationToken cancel)
    {
        if (threshold.Type == ThresholdType.Static)
            return keyIds.ToDictionary(keyId => keyId, _ => threshold.Value!.Value);

        var thresholds = new Dictionary<Guid, double>();
        foreach (var baseline in await baselineRepository.ListAsync(keyIds, cancel))
        {
            if (baseline.RateOf(threshold.Baseline!.Value) * threshold.Multiplier is { } value)
                thresholds[baseline.Id] = value;
        }

        return thresholds;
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
