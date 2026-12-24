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
            var definition = SecurityAlertDefinition.Find(rule.Type)!;
            // 重算舊告警失敗不能擋住新告警與通知。
            await AttemptAsync(() => RecountAsync(definition, rule, cooldown, now, cancel));
            await AttemptAsync(async () =>
            {
                raised += await RaiseAsync(definition, rule, cooldown, now, warnings, cancel);
                await NotifyAsync(definition, now, cancel);
            });
        }

        return new EvaluateSecurityAlertsResponse(raised) { Errors = errors, Warnings = warnings };

        // 一步失敗不影響其他步與其他規則；未存檔的半套變更丟掉，下一輪重算。
        async Task AttemptAsync(Func<Task> step)
        {
            try
            {
                await step();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add(ex);
                alertRepository.DiscardChanges();
            }
        }
    }

    /// <summary>
    /// Every unresolved alert, whether or not its target is still over the threshold: what it does below it
    /// belongs to the same attack.
    /// </summary>
    private async Task RecountAsync(
        SecurityAlertDefinition definition, SecurityAlertRule rule, TimeSpan cooldown, DateTimeOffset now,
        CancellationToken cancel)
    {
        var windowStart = WindowStart(rule, now);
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
        SecurityAlertDefinition definition, SecurityAlertRule rule, TimeSpan cooldown, DateTimeOffset now,
        List<string> warnings, CancellationToken cancel)
    {
        var boundary = SettledBefore(now);
        var offending = await statistics.OffendingAsync(
            definition, WindowStart(rule, now), boundary, rule.Threshold, NewTargetsPerRound, cancel);
        if (offending.Count == 0)
            return 0;

        // 空目標每種類型至多一筆，不占名額。
        var room = MaxUnresolvedPerType
            - await alertRepository.CountUnresolvedTargetsAsync(definition.Type, cancel);
        var admitted = new List<TargetActivity>();
        var heldBack = new List<TargetActivity>();
        foreach (var activity in offending)
            (activity.Target.Length == 0 || room-- > 0 ? admitted : heldBack).Add(activity);

        if (heldBack.Count > 0)
        {
            warnings.Add(
                $"{definition.Type} has {MaxUnresolvedPerType} unresolved alerts; further targets are pooled");
            await PoolAsync(definition, heldBack, admitted, cooldown, now, cancel);
        }

        foreach (var activity in admitted)
            alertRepository.Add(SecurityEventAlert.Raise(rule, activity, boundary, now));

        // 告警與「待通知」同一次存檔：送不出去或行程中止都由之後的一輪補送。
        await alertRepository.SaveChangesAsync(cancel);
        alertRepository.DiscardChanges();

        return admitted.Count;
    }

    /// <summary>
    /// Targets over the cap are not left unannounced: they share the alert without a target. Its count takes
    /// them in once, when it is raised; afterwards they only keep it alive, as the same events are seen again
    /// every round.
    /// </summary>
    private async Task PoolAsync(
        SecurityAlertDefinition definition, List<TargetActivity> heldBack, List<TargetActivity> admitted,
        TimeSpan cooldown, DateTimeOffset now, CancellationToken cancel)
    {
        var resolvedAt = await alertRepository.LastResolvedAtAsync(definition.Type, string.Empty, cancel);
        var fresh = heldBack.Where(a => resolvedAt is null || a.LastSeenAt > resolvedAt).ToList();
        if (fresh.Count == 0)
            return;

        var lastSeenAt = fresh.Max(a => a.LastSeenAt);
        if (await alertRepository.FindUnresolvedAsync(definition.Type, string.Empty, cancel) is { } pooled)
        {
            pooled.SeenAt(lastSeenAt);
            pooled.RemindIfDue(cooldown, now);
            return;
        }

        // 沒有目標的事件本身也達門檻時併成同一筆。
        var own = admitted.Find(a => a.Target.Length == 0)
            ?? new TargetActivity(string.Empty, 0, 0, 0, fresh[0].FirstSeenAt, lastSeenAt, null);
        admitted.RemoveAll(a => a.Target.Length == 0);
        admitted.Add(own with
        {
            Settled = own.Settled + fresh.Sum(a => a.InWindow),
            FirstSeenAt = fresh.Select(a => a.FirstSeenAt).Append(own.FirstSeenAt).Min(),
            LastSeenAt = own.LastSeenAt > lastSeenAt ? own.LastSeenAt : lastSeenAt,
            TenantId = null,
        });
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
    private static DateTimeOffset SettledBefore(DateTimeOffset now) => MinuteOf(now).AddMinutes(-1);

    // 列以起始時間歸屬窗口，一列涵蓋整分鐘：起點取到分鐘，短窗口才不會在跨分鐘時整列漏掉。
    private static DateTimeOffset WindowStart(SecurityAlertRule rule, DateTimeOffset now)
        => MinuteOf(now).AddMinutes(-rule.WindowMinutes);

    private static DateTimeOffset MinuteOf(DateTimeOffset at) => at.AddTicks(-(at.Ticks % TimeSpan.TicksPerMinute));

    private static DateTimeOffset Later(DateTimeOffset first, DateTimeOffset second)
        => first > second ? first : second;
}
