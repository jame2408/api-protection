using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.EvaluateSecurityAlerts;

/// <summary>One round: every enabled rule raises and recounts its alerts, then tells whoever handles them.</summary>
public class EvaluateSecurityAlertsHandler(
    ISecurityAlertSettingsRepository settingsRepository,
    ISecurityEventAlertRepository alertRepository,
    ISecurityEventStatistics statistics,
    INotificationSender notificationSender,
    TimeProvider clock
) : IEvaluateSecurityAlertsHandler
{
    private const int AlertsPerRead = 500;
    private const int NewTargetsPerRound = 100;

    // 不斷換來源的攻擊會一直產生新告警，每輪重算的成本跟著成長。
    private const int MaxUnresolvedPerType = 1000;

    public async Task<Result<EvaluateSecurityAlertsResponse, Failure>> HandleAsync(
        CancellationToken cancel = default)
    {
        var settings = await settingsRepository.FindAsync(cancel) ?? SecurityAlertSettings.CreateDefault();
        var cooldown = TimeSpan.FromMinutes(settings.CooldownMinutes);
        var now = clock.GetUtcNow();
        var raised = 0;
        var errors = new List<Exception>();
        var warnings = new List<string>();

        foreach (var rule in settings.Rules.Where(r => r.Enabled))
        {
            try
            {
                var definition = SecurityAlertDefinition.Find(rule.Type)!;
                await RecountAsync(definition, rule, cooldown, now, cancel);
                raised += await RaiseAsync(definition, rule, now, warnings, cancel);
                await NotifyAsync(definition, now, cancel);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 一條規則失敗不影響其他條；未存檔的半套變更丟掉，下一輪重算。
                errors.Add(ex);
                alertRepository.DiscardChanges();
            }
        }

        return new EvaluateSecurityAlertsResponse(raised) { Errors = errors, Warnings = warnings };
    }

    /// <summary>
    /// Every unresolved alert, whether or not its target is still over the threshold: what it does below it
    /// belongs to the same attack.
    /// </summary>
    private async Task RecountAsync(
        SecurityAlertDefinition definition, SecurityAlertRule rule, TimeSpan cooldown, DateTimeOffset now,
        CancellationToken cancel)
    {
        var windowStart = now.AddMinutes(-rule.WindowMinutes);
        string? after = null;
        while (true)
        {
            var alerts = await alertRepository.ListUnresolvedAsync(definition.Type, after, AlertsPerRead, cancel);
            foreach (var group in alerts.GroupBy(a => a.CountedThrough))
            {
                var from = group.Key;
                var boundary = Later(SettledBefore(now), from);
                var activity = (await statistics.ActivityAsync(
                        definition, group.Select(a => a.Target).ToList(), from, boundary, windowStart, cancel))
                    .ToDictionary(a => a.Target);
                foreach (var alert in group)
                {
                    var seen = activity.GetValueOrDefault(alert.Target)
                        ?? new TargetActivity(alert.Target, 0, 0, 0, default, default, null);
                    alert.Absorb(seen, boundary);
                    if (seen.InWindow >= rule.Threshold)
                        alert.RemindIfDue(cooldown, now);
                }
            }

            await alertRepository.SaveChangesAsync(cancel);
            alertRepository.DiscardChanges();
            if (alerts.Count < AlertsPerRead)
                return;

            after = alerts[^1].Target;
        }
    }

    private async Task<int> RaiseAsync(
        SecurityAlertDefinition definition, SecurityAlertRule rule, DateTimeOffset now, List<string> warnings,
        CancellationToken cancel)
    {
        var windowStart = now.AddMinutes(-rule.WindowMinutes);
        var targets = await statistics.OffendingTargetsAsync(
            definition, windowStart, rule.Threshold, NewTargetsPerRound, cancel);
        if (targets.Count == 0)
            return 0;

        // 空目標每種類型至多一筆，不占名額。
        var room = MaxUnresolvedPerType
            - await alertRepository.CountUnresolvedTargetsAsync(definition.Type, cancel);
        var admitted = targets.Where(target => target.Length == 0 || room-- > 0).ToList();
        if (admitted.Count < targets.Count)
        {
            warnings.Add(
                $"{definition.Type} has {MaxUnresolvedPerType} unresolved alerts; further targets get none");
        }

        var resolutions = await alertRepository.LatestResolutionsAsync(definition.Type, admitted, cancel);
        var raised = 0;
        // 剛結案的目標只看結案之後的事件，否則窗口內的舊事件會讓它立刻重開。
        foreach (var group in admitted.GroupBy(target => resolutions.TryGetValue(target, out var resolvedAt)
            ? Later(windowStart, resolvedAt.AddMicroseconds(1))
            : windowStart))
        {
            var since = group.Key;
            var boundary = Later(SettledBefore(now), since);
            foreach (var activity in await statistics.ActivityAsync(
                definition, group.ToList(), since, boundary, since, cancel))
            {
                if (activity.InWindow < rule.Threshold)
                    continue;

                alertRepository.Add(SecurityEventAlert.Raise(rule, activity, boundary, now));
                raised++;
            }
        }

        // 告警與「待通知」同一次存檔：送不出去或行程中止都由之後的一輪補送。
        await alertRepository.SaveChangesAsync(cancel);
        alertRepository.DiscardChanges();

        return raised;
    }

    private async Task NotifyAsync(
        SecurityAlertDefinition definition, DateTimeOffset now, CancellationToken cancel)
    {
        var pending = await alertRepository.PendingNotificationsAsync(
            definition.Type, SecurityAlertNotification.ListedTargets, cancel);
        if (pending.Total == 0)
            return;

        // 合併間隔：攻擊者換來源也只能讓同一規則每隔一段時間發一則。
        if (await alertRepository.LastNotifiedAtAsync(definition.Type, cancel) is { } last
            && now - last < SecurityAlertNotification.MinimumInterval)
        {
            return;
        }

        if (await notificationSender.SendAsync(SecurityAlertNotification.For(definition, pending), cancel))
            await alertRepository.MarkNotifiedAsync(definition.Type, now, cancel);
    }

    // 安全事件一列對應一分鐘、寫入另有批次延遲：上一分鐘以前的列才視為不再增加。
    private static DateTimeOffset SettledBefore(DateTimeOffset now)
        => now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute)).AddMinutes(-1);

    private static DateTimeOffset Later(DateTimeOffset first, DateTimeOffset second)
        => first > second ? first : second;
}
