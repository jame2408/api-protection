using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.EvaluateSecurityAlerts;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>When repeated security events become an alert, and when somebody is told.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class SecurityAlertEvaluationTests(MessagingFixture fixture) : IAsyncLifetime
{
    private const string Ip = "203.0.113.5";
    private static readonly string KeyId = "33333333-3333-3333-3333-333333333333";

    private readonly ManualTimeProvider _clock = new();
    private int _alreadySent;

    private RecordingNotificationSender Sender
        => (RecordingNotificationSender)fixture.Factory.Services.GetRequiredService<INotificationSender>();

    private Notification[] Sent => Sender.Sent.Skip(_alreadySent).ToArray();

    public async Task InitializeAsync()
    {
        _clock.Advance(TimeSpan.FromSeconds(30));
        _alreadySent = Sender.Sent.Count;
        await ClearAsync();
    }

    public Task DisposeAsync() => ClearAsync();

    [Theory]
    [InlineData("KEY_GUESSING", "API_KEY_REJECTED", "KEY_NOT_FOUND", 50, "High", "SourceIp", "猜測金鑰")]
    [InlineData("KEY_GUESSING", "API_KEY_REJECTED", "KEY_FORMAT_INVALID", 50, "High", "SourceIp", "猜測金鑰")]
    [InlineData("TOKEN_FORGERY", "TOKEN_REJECTED", "invalid_signature", 20, "High", "SourceIp", "偽造登入權杖")]
    [InlineData("TOKEN_FORGERY", "TOKEN_REJECTED", "invalid_claims", 20, "High", "SourceIp", "偽造登入權杖")]
    [InlineData("TOKEN_FORGERY", "TOKEN_REJECTED", "invalid", 20, "High", "SourceIp", "偽造登入權杖")]
    [InlineData("CROSS_TENANT_ATTEMPT", "CROSS_TENANT_DENIED", "tenant", 1, "High", "Subject", "嘗試跨租戶存取")]
    [InlineData("REVOKED_KEY_USED", "API_KEY_REJECTED", "KEY_REVOKED", 10, "Medium", "Key", "使用已撤銷的金鑰")]
    [InlineData("REVOKED_TOKEN_USED", "TOKEN_REJECTED", "revoked", 3, "High", "Subject", "使用已登出的權杖")]
    [InlineData("REVOKED_TOKEN_USED", "TOKEN_REJECTED", "signed_out", 3, "High", "Subject", "使用已登出的權杖")]
    public async Task ARule_FiresAtItsThresholdAndNotOneBefore(
        string type, string eventType, string reason, int threshold, string severity, string targetKind,
        string title)
    {
        if (threshold > 1)
            await RecordAsync(eventType, reason, threshold - 1);

        await EvaluateAsync();

        (await AlertsAsync()).Should().BeEmpty();

        await RecordAsync(eventType, reason, 1);
        await EvaluateAsync();

        var alert = (await AlertsAsync()).Should().ContainSingle().Subject;
        var expected = targetKind switch { "SourceIp" => Ip, "Subject" => "intruder", _ => KeyId };
        (alert.Type, alert.Target, alert.Count, alert.Status, alert.Threshold)
            .Should().Be((type, expected, threshold, AlertStatus.Open, threshold));
        alert.TenantId.Should().Be(targetKind == "SourceIp" ? null : "tenant-a");
        alert.LastNotifiedAt.Should().Be(_clock.GetUtcNow());
        var notification = Sent.Should().ContainSingle().Subject;
        notification.TenantId.Should().Be("platform");
        notification.Data.Should().Contain(new Dictionary<string, string>
        {
            ["type"] = type,
            ["severity"] = severity,
            ["alertCount"] = "1",
            ["recipientRole"] = "SecurityAdmin",
            ["alertId"] = alert.Id.ToString(),
            ["target"] = expected,
            ["count"] = $"{threshold}",
        });
        notification.Subject.Should().Contain(title);
        var label = targetKind switch { "SourceIp" => "來源 IP", "Subject" => "使用者", _ => "金鑰" };
        notification.Message.Should().Contain($"{label} {expected}");
        notification.Message.Should().Contain(expected).And.Contain($"{threshold} 次").And.Contain("UTC");
    }

    [Theory]
    [InlineData("API_KEY_REJECTED", "KEY_EXPIRED")]
    [InlineData("API_KEY_REJECTED", "SCOPE_INSUFFICIENT")]
    [InlineData("TOKEN_REJECTED", "expired")]
    [InlineData("TOKEN_REJECTED", "missing")]
    [InlineData("TOKEN_REJECTED", "KEY_NOT_FOUND")]
    [InlineData("CROSS_TENANT_DENIED", "consumer")]
    [InlineData("CROSS_TENANT_ACCESS", "tenant")]
    [InlineData("SIGNATURE_REJECTED", "KEY_REVOKED")]
    [InlineData("TOKEN_REJECTED", "unknown_client")]
    public async Task OtherEvents_DoNotCount(string eventType, string reason)
    {
        await RecordAsync(eventType, reason, 1000);

        await EvaluateAsync();

        (await AlertsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task EventsBeforeTheWindow_DoNotCount()
    {
        await RecordAsync("API_KEY_REJECTED", "KEY_NOT_FOUND", 10, ago: TimeSpan.FromMinutes(6));
        await RecordAsync("API_KEY_REJECTED", "KEY_NOT_FOUND", 49);

        await EvaluateAsync();

        (await AlertsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task TheCount_AccumulatesEveryEventExactlyOnce()
    {
        var row = await GuessAsync(50);
        await EvaluateAsync();
        await EvaluateAsync();
        await CountShouldBeAsync(50);

        await GrowAsync(row, 5);
        await EvaluateAsync();
        await CountShouldBeAsync(55);

        // 下一分鐘才寫進上一分鐘那一列（寫入端的批次延遲），仍要算到。
        _clock.Advance(TimeSpan.FromSeconds(40));
        await GrowAsync(row, 1);
        await GuessAsync(7);
        await EvaluateAsync();
        await EvaluateAsync();
        await CountShouldBeAsync(63);

        for (var minute = 0; minute < 10; minute++)
        {
            _clock.Advance(TimeSpan.FromMinutes(1));
            await EvaluateAsync();
        }

        await CountShouldBeAsync(63);

        // 未達門檻的量也屬於同一波攻擊。
        await GuessAsync(3);
        await EvaluateAsync();
        await CountShouldBeAsync(66);
        (await AlertsAsync()).Single().LastSeenAt.Should().Be(_clock.GetUtcNow());
    }

    [Fact]
    public async Task AWindowOfOneMinute_LosesNothingBetweenRounds()
    {
        await ConfigureAsync("KEY_GUESSING", threshold: 1, windowMinutes: 1);
        await GuessAsync(1);
        await EvaluateAsync();

        for (var round = 0; round < 6; round++)
        {
            await GuessAsync(1);
            _clock.Advance(TimeSpan.FromSeconds(30));
            await EvaluateAsync();
        }

        await CountShouldBeAsync(7);
    }

    [Fact]
    public async Task AContinuingAttack_IsAnnouncedAgainOnlyAfterTheCooldown()
    {
        await GuessAsync(50);
        await EvaluateAsync();

        _clock.Advance(TimeSpan.FromMinutes(30));
        await GuessAsync(50);
        await EvaluateAsync();
        Sent.Should().ContainSingle();

        _clock.Advance(TimeSpan.FromMinutes(31));
        await GuessAsync(50);
        await EvaluateAsync();

        Sent.Should().HaveCount(2);
        Sent[^1].Data["count"].Should().Be("150");
    }

    [Fact]
    public async Task NothingNewSinceTheLastNotification_IsNotAnnouncedAgain()
    {
        await ConfigureAsync("REVOKED_KEY_USED", threshold: 10, windowMinutes: 60, cooldownMinutes: 5);
        await RecordAsync("API_KEY_REJECTED", "KEY_REVOKED", 10);
        await EvaluateAsync();

        _clock.Advance(TimeSpan.FromMinutes(6));
        await EvaluateAsync();

        Sent.Should().ContainSingle();
    }

    [Fact]
    public async Task AnAcknowledgedAlert_KeepsCountingInSilence()
    {
        await GuessAsync(50);
        await EvaluateAsync();
        await ChangeAsync(alert => alert.Acknowledge("admin", _clock.GetUtcNow()));

        _clock.Advance(TimeSpan.FromMinutes(61));
        await GuessAsync(50);
        await EvaluateAsync();

        Sent.Should().ContainSingle();
        await CountShouldBeAsync(100);
    }

    [Fact]
    public async Task AResolvedAlert_IsReplacedOnlyByEventsAfterTheResolution()
    {
        await GuessAsync(50);
        await EvaluateAsync();
        _clock.Advance(TimeSpan.FromSeconds(10));
        await ChangeAsync(alert => alert.Resolve("admin", "blocked", _clock.GetUtcNow()));

        await EvaluateAsync();
        (await AlertsAsync()).Should().ContainSingle();

        _clock.Advance(TimeSpan.FromMinutes(1));
        await GuessAsync(49);
        await EvaluateAsync();
        (await AlertsAsync()).Should().ContainSingle();

        await GuessAsync(1);
        await EvaluateAsync();

        var alerts = await AlertsAsync();
        alerts.Should().HaveCount(2);
        alerts.Single(a => a.Status == AlertStatus.Open).Count.Should().Be(50);
        alerts.Single(a => a.Status == AlertStatus.Resolved).Count.Should().Be(50);

        // 開新告警後的累計也不得把舊事件算回來。
        _clock.Advance(TimeSpan.FromMinutes(2));
        await EvaluateAsync();
        (await AlertsAsync()).Single(a => a.Status == AlertStatus.Open).Count.Should().Be(50);
    }

    [Fact]
    public async Task AGrowingRow_CountsAfterTheResolutionOfItsTarget()
    {
        var row = await GuessAsync(50);
        await EvaluateAsync();
        _clock.Advance(TimeSpan.FromSeconds(5));
        await ChangeAsync(alert => alert.Resolve("admin", "blocked", _clock.GetUtcNow()));
        await EvaluateAsync();
        (await AlertsAsync()).Should().ContainSingle();

        _clock.Advance(TimeSpan.FromSeconds(5));
        await GrowAsync(row, 1);
        await EvaluateAsync();

        (await AlertsAsync()).Should().HaveCount(2)
            .And.ContainSingle(a => a.Status == AlertStatus.Open).Which.Count.Should().Be(51);
    }

    [Fact]
    public async Task JustResolvedTargets_DoNotCrowdOutNewOnes()
    {
        for (var i = 0; i < 100; i++)
            await RecordAsync("CROSS_TENANT_DENIED", "tenant", 50, subject: $"done-{i:000}");
        await EvaluateAsync();
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var alert in await db.SecurityEventAlerts.ToListAsync())
                alert.Resolve("admin", "blocked", _clock.GetUtcNow()).IsSuccess.Should().BeTrue();
            await db.SaveChangesAsync();
        }

        await RecordAsync("CROSS_TENANT_DENIED", "tenant", 1, subject: "newcomer");
        await EvaluateAsync();

        (await AlertsAsync()).Should().ContainSingle(a => a.Status == AlertStatus.Open)
            .Which.Target.Should().Be("newcomer");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task ARowThatStartedInTheOldestMinuteOfTheWindow_StillCounts(int windowMinutes)
    {
        await ConfigureAsync("KEY_GUESSING", threshold: 2, windowMinutes: windowMinutes);
        _clock.Advance(TimeSpan.FromSeconds(-25));
        var row = await GuessAsync(1);
        _clock.Advance(TimeSpan.FromSeconds(50));
        await GrowAsync(row, 1);

        _clock.Advance(TimeSpan.FromMinutes(windowMinutes - 1) + TimeSpan.FromSeconds(20));
        await EvaluateAsync();

        await CountShouldBeAsync(2);
    }

    [Fact]
    public async Task ARecountThatFails_DoesNotStopNewAlertsOrNotifications()
    {
        await GuessAsync(50, "192.0.2.1");
        await EvaluateAsync();
        _clock.Advance(TimeSpan.FromMinutes(5));
        await GuessAsync(50, "192.0.2.2");
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var statistics = new FailingFor(
            "KEY_GUESSING", scope.ServiceProvider.GetRequiredService<ISecurityEventStatistics>(), recountOnly: true);

        var result = await ActivatorUtilities
            .CreateInstance<EvaluateSecurityAlertsHandler>(scope.ServiceProvider, _clock, statistics)
            .HandleAsync();

        result.Value.Errors.Should().ContainSingle();
        (await AlertsAsync()).Should().HaveCount(2);
        Sent.Should().HaveCount(2);
    }

    [Fact]
    public async Task EventsWithoutATarget_StillRaiseAnAlert()
    {
        await RecordAsync("API_KEY_REJECTED", "overflow", 50, sourceIp: string.Empty);

        await EvaluateAsync();

        var alert = (await AlertsAsync()).Should().ContainSingle().Subject;
        alert.Target.Should().BeEmpty();
        var notification = Sent.Should().ContainSingle().Subject;
        notification.Data.Should().NotContainKey("target");
        notification.Message.Should().Contain("來源分散或不明");
    }

    [Fact]
    public async Task ANotificationThatFails_IsSentOnALaterRound()
    {
        await GuessAsync(50);
        await RecordAsync("CROSS_TENANT_DENIED", "tenant", 1);
        using (Sender.FailWhen(n => n.Data.GetValueOrDefault("type") == "KEY_GUESSING"))
            await EvaluateAsync();

        Sent.Should().ContainSingle().Which.Data["type"].Should().Be("CROSS_TENANT_ATTEMPT");
        (await AlertsAsync()).Single(a => a.Type == "KEY_GUESSING").LastNotifiedAt.Should().BeNull();

        await EvaluateAsync();

        Sent.Should().HaveCount(2);
        (await AlertsAsync()).Single(a => a.Type == "KEY_GUESSING").LastNotifiedAt.Should().Be(_clock.GetUtcNow());
    }

    [Fact]
    public async Task OneRule_SendsAtMostOneMessageEveryFiveMinutes()
    {
        await GuessAsync(60, "192.0.2.1");
        await GuessAsync(50, "192.0.2.2");
        await EvaluateAsync();

        var merged = Sent.Should().ContainSingle().Subject;
        merged.Data["alertCount"].Should().Be("2");
        merged.Data.Should().NotContainKeys("alertId", "target", "count");
        merged.Message.Should().Contain("192.0.2.1").And.Contain("192.0.2.2").And.Contain("110 次");

        _clock.Advance(TimeSpan.FromMinutes(1));
        await GuessAsync(50, "192.0.2.3");
        await EvaluateAsync();
        Sent.Should().ContainSingle();

        _clock.Advance(TimeSpan.FromMinutes(4));
        await EvaluateAsync();

        Sent.Should().HaveCount(2);
        Sent[^1].Data["target"].Should().Be("192.0.2.3");
    }

    [Fact]
    public async Task OnlyTheBusiestTargetsAreListed_AndTheRestAreTakenOnLaterRounds()
    {
        for (var i = 1; i <= 101; i++)
            await RecordAsync("CROSS_TENANT_DENIED", "tenant", 200 - i, subject: $"user-{i:000}");

        await EvaluateAsync();

        (await AlertsAsync()).Should().HaveCount(100).And.NotContain(a => a.Target == "user-101");
        var message = Sent.Should().ContainSingle().Subject.Message;
        message.Should().Contain("user-010").And.NotContain("user-011").And.Contain("另有 90 個");

        await EvaluateAsync();

        (await AlertsAsync()).Should().HaveCount(101);
    }

    [Fact]
    public async Task UnresolvedAlertsOfAType_AreCapped_ExceptTheOneWithoutATarget()
    {
        await SeedUnresolvedAsync(999);

        (await EvaluateAsync()).Warnings.Should().BeEmpty("nothing was held back");
        await GuessAsync(60, "192.0.2.1");
        await GuessAsync(70, "192.0.2.2");
        await RecordAsync("API_KEY_REJECTED", "overflow", 50, sourceIp: string.Empty);

        var first = await EvaluateAsync();
        var second = await EvaluateAsync();

        first.Warnings.Should().ContainSingle().Which.Should().Contain("KEY_GUESSING");
        second.Warnings.Should().ContainSingle();
        first.AlertsRaised.Should().Be(2);
        second.AlertsRaised.Should().Be(0);
        var targets = (await AlertsAsync()).Select(a => a.Target).ToList();
        targets.Should().HaveCount(1001).And.Contain([string.Empty, "192.0.2.2"]).And.NotContain("192.0.2.1");
        (await SpreadAsync()).Count.Should().Be(110, "the empty target's own 50 and the 60 held back");
    }

    [Fact]
    public async Task TargetsHeldBackByTheCap_AreAnnouncedThroughTheAlertWithoutATarget()
    {
        await SeedUnresolvedAsync(1000);
        await EvaluateAsync();
        _clock.Advance(TimeSpan.FromMinutes(6));
        var alreadySent = Sent.Length;
        var row = await GuessAsync(60, "192.0.2.1");
        await GuessAsync(70, "192.0.2.2");

        await EvaluateAsync();
        await EvaluateAsync();

        var spread = await SpreadAsync();
        (spread.Count, spread.LastSeenAt, spread.Status).Should().Be((130, _clock.GetUtcNow(), AlertStatus.Open));
        Sent.Skip(alreadySent).Should().ContainSingle().Which.Message.Should().Contain("來源分散或不明");

        _clock.Advance(TimeSpan.FromMinutes(61));
        await GuessAsync(60, "192.0.2.3");
        await EvaluateAsync();

        spread = await SpreadAsync();
        (spread.Count, spread.LastSeenAt).Should().Be((130, _clock.GetUtcNow()));
        spread.LastNotifiedAt.Should().Be(_clock.GetUtcNow());

        await ChangeAsync(a => a.Resolve("admin", "blocked", _clock.GetUtcNow()), string.Empty);
        await EvaluateAsync();
        (await AlertsAsync()).Count(a => a.Target.Length == 0).Should().Be(1);

        _clock.Advance(TimeSpan.FromSeconds(5));
        await GuessAsync(60, "192.0.2.4");
        await EvaluateAsync();
        (await AlertsAsync()).Count(a => a.Target.Length == 0).Should().Be(2);
    }

    [Fact]
    public async Task ADisabledRule_IsNotEvaluated()
    {
        await ConfigureAsync("KEY_GUESSING", enabled: false);
        await GuessAsync(1000);

        await EvaluateAsync();

        (await AlertsAsync()).Should().BeEmpty();
        Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task ARuleThatFails_DoesNotStopTheOthers()
    {
        await GuessAsync(50);
        await RecordAsync("CROSS_TENANT_DENIED", "tenant", 1);
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var statistics = new FailingFor(
            "KEY_GUESSING", scope.ServiceProvider.GetRequiredService<ISecurityEventStatistics>());

        var result = await ActivatorUtilities
            .CreateInstance<EvaluateSecurityAlertsHandler>(scope.ServiceProvider, _clock, statistics)
            .HandleAsync();

        result.Value.Errors.Should().ContainSingle();
        (await AlertsAsync()).Should().ContainSingle().Which.Type.Should().Be("CROSS_TENANT_ATTEMPT");
    }

    private Task<Guid> GuessAsync(long count, string sourceIp = Ip)
        => RecordAsync("API_KEY_REJECTED", "KEY_NOT_FOUND", count, sourceIp: sourceIp);

    private async Task<Guid> RecordAsync(
        string type, string reason, long count, TimeSpan ago = default, string sourceIp = Ip,
        string subject = "intruder")
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var at = _clock.GetUtcNow() - ago;
        var id = Guid.NewGuid();
        db.SecurityEvents.Add(new()
        {
            EventId = id,
            Type = type,
            Reason = reason,
            SourceIp = sourceIp,
            Subject = subject,
            TenantId = "tenant-a",
            KeyId = Guid.Parse(KeyId),
            Count = count,
            FirstSeenAt = at,
            LastSeenAt = at,
        });
        await db.SaveChangesAsync();

        return id;
    }

    private async Task GrowAsync(Guid eventId, long by)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SecurityEvents
            .Where(e => e.EventId == eventId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(e => e.Count, e => e.Count + by)
                .SetProperty(e => e.LastSeenAt, _clock.GetUtcNow()));
    }

    private async Task<EvaluateSecurityAlertsResponse> EvaluateAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();

        var result = await ActivatorUtilities
            .CreateInstance<EvaluateSecurityAlertsHandler>(scope.ServiceProvider, _clock)
            .HandleAsync();

        result.Value.Errors.Should().BeEmpty();

        return result.Value;
    }

    private async Task ConfigureAsync(
        string type, bool enabled = true, int? threshold = null, int? windowMinutes = null, int cooldownMinutes = 60)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var settings = SecurityAlertSettings.CreateDefault();
        var rules = settings.Rules
            .Select(r => r.Type == type
                ? r with
                {
                    Enabled = enabled,
                    Threshold = threshold ?? r.Threshold,
                    WindowMinutes = windowMinutes ?? r.WindowMinutes,
                }
                : r)
            .ToList();
        settings.Change(cooldownMinutes, rules, new Actor(ActorType.User, "root", "root"), _clock.GetUtcNow());
        db.SecurityAlertSettings.Add(settings);
        await db.SaveChangesAsync();
    }

    private async Task<List<SecurityEventAlert>> AlertsAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().SecurityEventAlerts
            .AsNoTracking().ToListAsync();
    }

    private async Task ChangeAsync(
        Func<SecurityEventAlert, Result<SecurityEventAlert, Failure>> change, string? target = null)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        change(await db.SecurityEventAlerts.SingleAsync(a => target == null || a.Target == target)).IsSuccess.Should().BeTrue();
        await db.SaveChangesAsync();
    }

    private async Task SeedUnresolvedAsync(int count)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var at = _clock.GetUtcNow();
        db.SecurityEventAlerts.AddRange(Enumerable.Range(0, count).Select(i => SecurityEventAlert.Raise(
            new SecurityAlertRule("KEY_GUESSING", true, 50, 5),
            new TargetActivity($"old-{i}", 0, 50, 50, at, at, null), at, at)));
        await db.SaveChangesAsync();
    }

    private async Task<SecurityEventAlert> SpreadAsync()
        => (await AlertsAsync()).Single(a => a.Target.Length == 0);

    private async Task CountShouldBeAsync(long expected)
        => (await AlertsAsync()).Should().ContainSingle().Which.Count.Should().Be(expected);

    private async Task ClearAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.SecurityEvents.ExecuteDeleteAsync();
        await db.SecurityEventAlerts.ExecuteDeleteAsync();
        await db.SecurityAlertSettings.ExecuteDeleteAsync();
    }

    private sealed class FailingFor(string type, ISecurityEventStatistics inner, bool recountOnly = false)
        : ISecurityEventStatistics
    {
        public Task<IReadOnlyList<TargetActivity>> OffendingAsync(
            SecurityAlertDefinition definition, DateTimeOffset since, DateTimeOffset boundary, long threshold, int take,
            CancellationToken cancel = default)
            => definition.Type == type && !recountOnly
                ? Task.FromException<IReadOnlyList<TargetActivity>>(new TimeoutException("unavailable"))
                : inner.OffendingAsync(definition, since, boundary, threshold, take, cancel);

        public Task<IReadOnlyList<TargetActivity>> ActivityAsync(
            SecurityAlertDefinition definition, IReadOnlyCollection<string> targets, DateTimeOffset from,
            DateTimeOffset boundary, DateTimeOffset windowStart, CancellationToken cancel = default)
            => definition.Type == type && recountOnly
                ? Task.FromException<IReadOnlyList<TargetActivity>>(new TimeoutException("unavailable"))
                : inner.ActivityAsync(definition, targets, from, boundary, windowStart, cancel);
    }
}
