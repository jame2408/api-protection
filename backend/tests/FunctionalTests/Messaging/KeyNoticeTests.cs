using System.Net;
using System.Net.Http.Headers;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Notifications;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.NotifyKeyHolders;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Key holders are told about keys that expire soon or lie unused (api-spec.md §3.2.12).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed partial class KeyNoticeTests(MessagingFixture fixture) : IAsyncLifetime
{
    private readonly ManualTimeProvider _clock = new();
    private readonly string _tenant = $"tenant-{Guid.NewGuid():N}";
    private PlatformSettingsSnapshot _settings = PlatformSettings.Defaults;
    private int _alreadySent;

    private RecordingNotificationSender Sender
        => (RecordingNotificationSender)fixture.Factory.Services.GetRequiredService<INotificationSender>();

    private Notification[] Sent => Sender.Sent.Skip(_alreadySent).Where(n => n.TenantId == _tenant).ToArray();

    // 掃描是全平台的：只留本測試的金鑰，結果才不受其他測試留下的資料影響。
    public async Task InitializeAsync()
    {
        _alreadySent = Sender.Sent.Count;
        await WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            """DELETE FROM "ApiKeys"; DELETE FROM "ApiKeyUsage"; DELETE FROM "KeyNotices"; DELETE FROM "KeyNoticeScanState";"""));
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AKey_IsAnnouncedAtTheNoticePeriodAndAgainSevenDaysBefore_OnceEach()
    {
        var key = await SeedAsync("billing", expiresIn: TimeSpan.FromDays(30) + TimeSpan.FromSeconds(1));

        await ScanAsync();
        Sent.Should().BeEmpty();

        _clock.Advance(TimeSpan.FromSeconds(1));
        await ScanAsync();
        await ScanAsync();

        var first = Sent.Should().ContainSingle().Subject;
        first.Data.Should().Contain(new Dictionary<string, string>
        {
            ["type"] = "KEY_EXPIRING",
            ["severity"] = "Medium",
            ["keyCount"] = "1",
            ["recipientRole"] = "TenantAdmin",
        });
        first.Message.Should().Contain("billing").And.Contain(key.ToString()).And.Contain("consumer-a")
            .And.Contain("建立新金鑰").And.Contain("輪替不會延長效期")
            .And.Contain(_clock.GetUtcNow().AddDays(30).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
            .And.NotContain("apk_");

        _clock.Advance(TimeSpan.FromDays(23) - TimeSpan.FromSeconds(1));
        await ScanAsync();
        Sent.Should().ContainSingle();

        _clock.Advance(TimeSpan.FromSeconds(1));
        await ScanAsync();
        _clock.Advance(TimeSpan.FromDays(3));
        await ScanAsync();

        Sent.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(30, 5)]
    [InlineData(7, 6)]
    [InlineData(3, 2)]
    public async Task AKeyFirstSeenCloseToExpiry_IsAnnouncedOnlyOnce(int notice, int daysLeft)
    {
        _settings = _settings with { KeyExpiryNoticeDays = notice };
        await SeedAsync("late", expiresIn: TimeSpan.FromDays(daysLeft));

        await ScanAsync();
        _clock.Advance(TimeSpan.FromDays(1));
        await ScanAsync();

        Sent.Should().ContainSingle();
    }

    [Theory]
    [InlineData(ApiKeyStatus.Suspended, 1)]
    [InlineData(ApiKeyStatus.Locked, 1)]
    [InlineData(ApiKeyStatus.Revoked, 0)]
    [InlineData(ApiKeyStatus.Expired, 0)]
    public async Task OnlyKeysThatAreNotFinished_AreAnnounced(ApiKeyStatus status, int expected)
    {
        var key = await SeedAsync("state", expiresIn: TimeSpan.FromDays(10));
        await SetAsync(key, k => k.Status, status);

        await ScanAsync();

        Sent.Should().HaveCount(expected);
    }

    [Fact]
    public async Task AKeyWithASuccessor_OrAlreadyPastExpiry_IsNotAnnounced()
    {
        var rotated = await SeedAsync("rotated", expiresIn: TimeSpan.FromDays(10));
        await SetAsync(rotated, k => k.SuccessorKeyId, Guid.NewGuid());
        await SeedAsync("over", expiresIn: TimeSpan.Zero);

        await ScanAsync();

        Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task NoticePeriodZero_TurnsTheNoticeOff()
    {
        _settings = _settings with { KeyExpiryNoticeDays = 0 };
        await SeedAsync("quiet", expiresIn: TimeSpan.FromDays(1));

        await ScanAsync();

        Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task ATenantsKeys_AreMergedIntoOneMessage_ListingAtMostTwenty()
    {
        for (var i = 0; i < 25; i++)
            await SeedAsync($"bulk-{i:D2}", expiresIn: TimeSpan.FromDays(10 + i * 0.1));
        var other = $"tenant-{Guid.NewGuid():N}";
        await SeedAsync("theirs", expiresIn: TimeSpan.FromDays(10), tenant: other);

        var result = await ScanAsync();

        result.ExpiryKeysNotified.Should().Be(26);
        var notification = Sent.Should().ContainSingle().Subject;
        notification.Data["keyCount"].Should().Be("25");
        notification.Message.Should().Contain("25 把").And.Contain("bulk-19").And.NotContain("bulk-20")
            .And.Contain("另有 5 把").And.NotContain("theirs");
        Sender.Sent.Skip(_alreadySent).Should().ContainSingle(n => n.TenantId == other);
    }

    [Fact]
    public async Task AMessageThatDoesNotGetThrough_IsSentInALaterRound()
    {
        await SeedAsync("retry", expiresIn: TimeSpan.FromDays(10));
        using (Sender.FailWhen(n => n.TenantId == _tenant))
            (await ScanAsync()).ExpiryKeysNotified.Should().Be(0);

        await ScanAsync();
        await ScanAsync();

        Sent.Should().ContainSingle();
    }

    [Fact]
    public async Task TheProductionJob_SendsTheNotice()
    {
        var host = fixture.Factory.Services.GetRequiredService<TimeProvider>();
        await SeedAsync("job", expiresIn: host.GetUtcNow() - _clock.GetUtcNow() + TimeSpan.FromDays(10));
        using var job = new KeyNoticeBackgroundService(
            fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new BackgroundJobOptions { KeyNoticeInterval = TimeSpan.FromHours(1) }),
            NullLogger<KeyNoticeBackgroundService>.Instance);

        await job.StartAsync(CancellationToken.None);
        for (var i = 0; i < 100 && Sent.Length == 0; i++)
            await Task.Delay(50);
        await job.StopAsync(CancellationToken.None);

        Sent.Should().ContainSingle();
    }

    [Fact]
    public async Task AnUnusedKey_IsAnnouncedOncePerIdlePeriod()
    {
        AtHostTime();
        var key = await SeedUnusedAsync("idle", age: TimeSpan.FromDays(90) - TimeSpan.FromSeconds(1));

        await ScanAsync();
        Sent.Should().BeEmpty();

        _clock.Advance(TimeSpan.FromSeconds(1));
        (await ScanAsync()).UnusedKeysNotified.Should().Be(1);
        await ScanAsync();

        var first = Sent.Should().ContainSingle().Subject;
        first.Data.Should().Contain("type", "KEY_UNUSED").And.Contain("keyCount", "1")
            .And.Contain("recipientRole", "TenantAdmin");
        first.Message.Should().Contain("idle").And.Contain(key.ToString()).And.Contain("consumer-a")
            .And.Contain("從未使用").And.NotContain("自動暫停");

        await UsedAsync(key, _clock.GetUtcNow().AddDays(1));
        _clock.Advance(TimeSpan.FromDays(91) - TimeSpan.FromSeconds(1));
        await ScanAsync();
        Sent.Should().ContainSingle();

        _clock.Advance(TimeSpan.FromSeconds(1));
        await ScanAsync();
        await ScanAsync();

        Sent.Should().HaveCount(2);
    }

    [Fact]
    public async Task AKeyUsedRecently_IsNotAnnounced_HoweverOldItIs()
    {
        AtHostTime();
        var key = await SeedUnusedAsync("busy", age: TimeSpan.FromDays(300));
        await UsedAsync(key, _clock.GetUtcNow().AddDays(-89));

        await ScanAsync();

        Sent.Should().BeEmpty();
    }

    [Theory]
    [InlineData(ApiKeyStatus.Suspended)]
    [InlineData(ApiKeyStatus.Locked)]
    [InlineData(ApiKeyStatus.Rotating)]
    [InlineData(ApiKeyStatus.Revoked)]
    public async Task OnlyActiveKeys_CountAsUnused(ApiKeyStatus status)
    {
        AtHostTime();
        var key = await SeedUnusedAsync("state", age: TimeSpan.FromDays(100));
        await SetAsync(key, k => k.Status, status);

        await ScanAsync();

        Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task FourteenDaysAfterTheNotice_AStillUnusedKey_IsSuspendedByTheSystem()
    {
        AtHostTime();
        _settings = _settings with { SuspendUnusedKeys = true };
        var key = await SeedUnusedAsync("forgotten", age: TimeSpan.FromDays(100));

        (await ScanAsync()).KeysSuspended.Should().Be(0, "it has only just been announced");
        Sent.Should().ContainSingle().Which.Message.Should().Contain("14 天").And.Contain("自動暫停");
        _clock.Advance(TimeSpan.FromDays(14) - TimeSpan.FromSeconds(1));
        await HeartbeatAsync();
        (await ScanAsync()).KeysSuspended.Should().Be(0);

        _clock.Advance(TimeSpan.FromSeconds(1));
        (await ScanAsync()).KeysSuspended.Should().Be(1);

        await WithDbAsync(async db =>
        {
            var suspended = await db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == key);
            (suspended.Status, suspended.SuspendedBySecurity).Should().Be((ApiKeyStatus.Suspended, false));
            var message = await db.OutboxMessages.AsNoTracking()
                .SingleAsync(m => m.AggregateId == key.ToString() && m.EventType == "KeySuspended");
            var envelope = OutboxRelay.ToEnvelope(message);
            envelope.Actor.Type.Should().Be(ActorType.System);
            envelope.TenantId.Should().Be(_tenant);
            envelope.Payload.GetProperty("reason").GetString().Should().Contain("未使用");
        });
    }

    [Fact]
    public async Task AKeyUsedAfterTheNotice_IsNotSuspended()
    {
        AtHostTime();
        _settings = _settings with { SuspendUnusedKeys = true };
        var key = await SeedUnusedAsync("woken", age: TimeSpan.FromDays(100));
        await ScanAsync();

        await UsedAsync(key, _clock.GetUtcNow().AddDays(1));
        _clock.Advance(TimeSpan.FromDays(20));
        await HeartbeatAsync();

        (await ScanAsync()).KeysSuspended.Should().Be(0);

        // 再度閒置滿期限：是新的一次，要重新通知，不能拿上一次的通知直接暫停。
        _clock.Advance(TimeSpan.FromDays(71));
        await HeartbeatAsync();
        var idleAgain = await ScanAsync();

        (idleAgain.KeysSuspended, idleAgain.UnusedKeysNotified).Should().Be((0, 1));
    }

    [Theory]
    [InlineData(90, false)]
    [InlineData(0, true)]
    public async Task NothingIsSuspended_WhileTheSwitchOrTheNoticeIsOff(int noticeDays, bool suspend)
    {
        AtHostTime();
        await SeedUnusedAsync("kept", age: TimeSpan.FromDays(100));
        await ScanAsync();
        _settings = _settings with { UnusedKeyNoticeDays = noticeDays, SuspendUnusedKeys = suspend };
        _clock.Advance(TimeSpan.FromDays(30));
        await HeartbeatAsync();

        (await ScanAsync()).KeysSuspended.Should().Be(0);
    }

    [Fact]
    public async Task AfterATelemetryOutage_NothingIsSuspendedForFourteenDays()
    {
        AtHostTime();
        _settings = _settings with { SuspendUnusedKeys = true };
        await SeedUnusedAsync("forgotten", age: TimeSpan.FromDays(100));
        await ScanAsync();
        _clock.Advance(TimeSpan.FromDays(14));
        await HeartbeatAsync(ago: TimeSpan.FromDays(1) + TimeSpan.FromSeconds(1));

        var blind = await ScanAsync();

        blind.KeysSuspended.Should().Be(0);
        blind.Warnings.Should().ContainSingle();

        var waits = new[] { TimeSpan.Zero, TimeSpan.FromDays(13), TimeSpan.FromDays(1) - TimeSpan.FromSeconds(1) };
        foreach (var wait in waits)
        {
            _clock.Advance(wait);
            await HeartbeatAsync();
            var held = await ScanAsync();
            held.KeysSuspended.Should().Be(0);
            held.Warnings.Should().ContainSingle();
        }

        _clock.Advance(TimeSpan.FromSeconds(1));
        await HeartbeatAsync();
        var trusted = await ScanAsync();

        trusted.KeysSuspended.Should().Be(1);
        trusted.Warnings.Should().BeEmpty();
    }

    // 開關關著時送出的通知沒有說會暫停，不能拿它起算。
    [Fact]
    public async Task TurningTheSwitchOn_WarnsFirst_AndSuspendsFourteenDaysAfterThatWarning()
    {
        AtHostTime();
        await SeedUnusedAsync("forgotten", age: TimeSpan.FromDays(100));
        await ScanAsync();
        Sent.Should().ContainSingle().Which.Message.Should().NotContain("自動暫停");
        _clock.Advance(TimeSpan.FromDays(30));
        await HeartbeatAsync();
        _settings = _settings with { SuspendUnusedKeys = true };

        var warned = await ScanAsync();
        await ScanAsync();

        (warned.KeysSuspended, warned.UnusedKeysNotified).Should().Be((0, 1));
        Sent.Should().HaveCount(2);
        Sent[1].Message.Should().Contain("14 天").And.Contain("自動暫停");
        _clock.Advance(TimeSpan.FromDays(14) - TimeSpan.FromSeconds(1));
        await HeartbeatAsync();
        (await ScanAsync()).KeysSuspended.Should().Be(0);
        _clock.Advance(TimeSpan.FromSeconds(1));
        (await ScanAsync()).KeysSuspended.Should().Be(1);
    }

    // 中斷時沒有任何待暫停的金鑰、開關也沒打開，一樣要記下來。
    [Fact]
    public async Task AnOutage_IsRememberedWhenNothingIsDueAndTheSwitchIsOff()
    {
        AtHostTime();
        await SeedUnusedAsync("forgotten", age: TimeSpan.FromDays(100));
        _settings = _settings with { SuspendUnusedKeys = true };
        await ScanAsync();
        _settings = _settings with { SuspendUnusedKeys = false };
        _clock.Advance(TimeSpan.FromDays(10));
        await HeartbeatAsync(ago: TimeSpan.FromDays(2));
        await ScanAsync();
        _settings = _settings with { SuspendUnusedKeys = true };

        // 通知已滿 14 天，但距中斷還不到。
        _clock.Advance(TimeSpan.FromDays(4));
        await HeartbeatAsync();
        (await ScanAsync()).KeysSuspended.Should().Be(0);
        _clock.Advance(TimeSpan.FromDays(10) - TimeSpan.FromSeconds(1));
        await HeartbeatAsync();
        (await ScanAsync()).KeysSuspended.Should().Be(0);
        _clock.Advance(TimeSpan.FromSeconds(1));
        await HeartbeatAsync();
        (await ScanAsync()).KeysSuspended.Should().Be(1);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public async Task AJobThatStoodStillForOverADay_CountsAsAnOutage(int secondsOverADay, int suspended)
    {
        AtHostTime();
        _settings = _settings with { SuspendUnusedKeys = true };
        await SeedUnusedAsync("forgotten", age: TimeSpan.FromDays(100));
        await ScanAsync();
        _clock.Advance(TimeSpan.FromDays(14));
        await HeartbeatAsync(lastRun: TimeSpan.FromDays(1) + TimeSpan.FromSeconds(secondsOverADay));

        (await ScanAsync()).KeysSuspended.Should().Be(suspended);

        _clock.Advance(TimeSpan.FromDays(14));
        await HeartbeatAsync();
        (await ScanAsync()).KeysSuspended.Should().Be(1 - suspended);
    }

    [Fact]
    public async Task WhereNoKeyWasEverUsed_NoOutageIsRecorded_AndNothingIsSuspended()
    {
        AtHostTime();
        _settings = _settings with { SuspendUnusedKeys = true };
        await SeedAsync("new", expiresIn: TimeSpan.FromDays(3000), age: TimeSpan.FromDays(100));
        await ScanAsync();
        _clock.Advance(TimeSpan.FromHours(23));

        (await ScanAsync()).KeysSuspended.Should().Be(0);

        (await LastOutageAsync()).Should().BeNull();
    }

    [Fact]
    public async Task ASuspension_IsAnnouncedToTheTenant_InOneMessagePerRound()
    {
        AtHostTime();
        _settings = _settings with { SuspendUnusedKeys = true };
        var first = await SeedUnusedAsync("first", age: TimeSpan.FromDays(100));
        var second = await SeedUnusedAsync("second", age: TimeSpan.FromDays(99));
        await ScanAsync();
        _clock.Advance(TimeSpan.FromDays(14));
        await HeartbeatAsync();

        await ScanAsync();
        await ScanAsync();

        var notice = Suspensions().Should().ContainSingle().Subject;
        notice.Data.Should().Contain("keyCount", "2").And.Contain("recipientRole", "TenantAdmin")
            .And.Contain("severity", "High");
        notice.Message.Should().Contain("first").And.Contain(first.ToString()).And.Contain("second")
            .And.Contain(second.ToString()).And.Contain("consumer-a").And.Contain("14 天").And.Contain("未使用")
            .And.Contain($"/api/v1/tenants/{_tenant}/keys/{{keyId}}/resume");
    }

    [Fact]
    public async Task ASuspensionNoticeThatDoesNotGetThrough_DoesNotStopTheSuspension_AndIsSentLater()
    {
        AtHostTime();
        _settings = _settings with { SuspendUnusedKeys = true };
        var key = await SeedUnusedAsync("unheard", age: TimeSpan.FromDays(100));
        await ScanAsync();
        _clock.Advance(TimeSpan.FromDays(14));
        await HeartbeatAsync();

        using (Sender.FailWhen(n => n.TenantId == _tenant))
            (await ScanAsync()).KeysSuspended.Should().Be(1);

        await WithDbAsync(async db => (await db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == key))
            .Status.Should().Be(ApiKeyStatus.Suspended));
        Suspensions().Should().BeEmpty();

        // 功能在通知送出前被關掉，欠的通知仍要送。
        _settings = _settings with { UnusedKeyNoticeDays = 0, SuspendUnusedKeys = false };
        await ScanAsync();
        await ScanAsync();

        Suspensions().Should().ContainSingle();
    }

    [Fact]
    public async Task AKeyResumedBeforeItsNoticeGotThrough_IsNeverAnnouncedAsSuspended()
    {
        AtHostTime();
        _settings = _settings with { SuspendUnusedKeys = true };
        var key = await SeedUnusedAsync("back", age: TimeSpan.FromDays(100));
        await ScanAsync();
        _clock.Advance(TimeSpan.FromDays(14));
        await HeartbeatAsync();
        using (Sender.FailWhen(n => n.TenantId == _tenant))
            (await ScanAsync()).KeysSuspended.Should().Be(1);
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestTokenFactory.CreateTenantAdminToken(tenantId: _tenant));
        var url = $"/api/v1/tenants/{_tenant}/keys/{key}";
        using var resumed = await client.PostAsync($"{url}/resume", null);
        resumed.StatusCode.Should().Be(HttpStatusCode.OK);
        // 之後由人暫停：不是「久未使用」，不能拿舊的待送通知來講。
        using var suspended = await client.PostAsync(
            $"{url}/suspend", System.Net.Http.Json.JsonContent.Create(new { reason = "maintenance" }));
        suspended.StatusCode.Should().Be(HttpStatusCode.OK);

        await ScanAsync();

        Suspensions().Should().BeEmpty();
    }

    private Notification[] Suspensions()
        => Sent.Where(n => n.Data["type"] == "KEY_SUSPENDED_UNUSED").ToArray();

    [Theory]
    [InlineData(ApiKeyStatus.Suspended, "resume")]
    [InlineData(ApiKeyStatus.Locked, "unlock")]
    public async Task ARestoredKey_StartsItsIdlePeriodAgain(ApiKeyStatus stopped, string restore)
    {
        AtHostTime();
        _settings = _settings with { SuspendUnusedKeys = true };
        var key = await SeedUnusedAsync("restored", age: TimeSpan.FromDays(100));
        await ScanAsync();
        _clock.Advance(TimeSpan.FromDays(14));
        await HeartbeatAsync();
        if (stopped == ApiKeyStatus.Suspended)
            (await ScanAsync()).KeysSuspended.Should().Be(1);
        else
            await SetAsync(key, k => k.Status, stopped);
        // 主機的時鐘是凍結的；恢復要記在通知之後的時間，所以讓這個主機用測試的時鐘。
        await using var host = fixture.Factory.WithWebHostBuilder(builder => builder.ConfigureServices(
            services => services.AddSingleton<TimeProvider>(_clock)));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            restore == "resume"
                ? TestTokenFactory.CreateTenantAdminToken(tenantId: _tenant)
                : TestTokenFactory.CreateSecurityAdminToken());
        using var response = await client.PostAsync($"/api/v1/tenants/{_tenant}/keys/{key}/{restore}", null);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        await HeartbeatAsync();
        var right = await ScanAsync();
        (right.KeysSuspended, right.UnusedKeysNotified).Should().Be((0, 0));
        _clock.Advance(TimeSpan.FromDays(90));
        await HeartbeatAsync();
        var idleAgain = await ScanAsync();
        (idleAgain.KeysSuspended, idleAgain.UnusedKeysNotified).Should().Be((0, 1));
        _clock.Advance(TimeSpan.FromDays(14));
        await HeartbeatAsync();
        (await ScanAsync()).KeysSuspended.Should().Be(1);
    }

    [Fact]
    public async Task KeysOfASuspendedTenant_AreLeftAlone()
    {
        AtHostTime();
        await SeedUnusedAsync("blocked", age: TimeSpan.FromDays(100));
        await WithDbAsync(async db =>
        {
            await db.Database.ExecuteSqlAsync(
                $"""INSERT INTO "Tenants" ("Id", "Name", "Status", "CreatedAt") VALUES ({_tenant}, {_tenant}, 'Suspended', now())""");
        });

        await ScanAsync();

        Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task AnUnusedNoticeThatDoesNotGetThrough_IsSentAgain_AndDoesNotStartTheFourteenDays()
    {
        AtHostTime();
        _settings = _settings with { SuspendUnusedKeys = true };
        await SeedUnusedAsync("unheard", age: TimeSpan.FromDays(100));
        using (Sender.FailWhen(n => n.TenantId == _tenant))
            await ScanAsync();
        _clock.Advance(TimeSpan.FromDays(14));
        await HeartbeatAsync();

        var result = await ScanAsync();

        (result.UnusedKeysNotified, result.KeysSuspended).Should().Be((1, 0));
    }

    // 只寫日誌等於沒有人收到：不能記成「已通知」，更不能據此暫停。
    [Fact]
    public async Task WithoutAChannelThatReachesAnyone_NothingIsMarkedOrSuspended_AndAllIsSaidOnceThereIsOne()
    {
        AtHostTime();
        _settings = _settings with { SuspendUnusedKeys = true };
        var unused = await SeedUnusedAsync("forgotten", age: TimeSpan.FromDays(100));
        await SeedAsync("expiring", expiresIn: TimeSpan.FromDays(25));
        var logOnly = new LogNotificationSender(NullLogger<LogNotificationSender>.Instance);

        (await ScanAsync(logOnly)).Should().BeEquivalentTo(new KeyNoticeScanResponse(0, 0, 0));
        _clock.Advance(TimeSpan.FromDays(15));
        await HeartbeatAsync();
        (await ScanAsync(logOnly)).KeysSuspended.Should().Be(0);

        await WithDbAsync(async db =>
        {
            (await db.KeyNotices.CountAsync()).Should().Be(0);
            (await db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == unused)).Status.Should().Be(ApiKeyStatus.Active);
            (await db.KeyNoticeScanStates.AsNoTracking().SingleAsync()).LastRunAt
                .Should().BeCloseTo(_clock.GetUtcNow(), TimeSpan.FromMilliseconds(1), "outages are still watched for");
        });

        var told = await ScanAsync();

        (told.ExpiryKeysNotified, told.UnusedKeysNotified, told.KeysSuspended).Should().Be((1, 1, 0));
        _clock.Advance(TimeSpan.FromDays(14));
        await HeartbeatAsync();
        (await ScanAsync()).KeysSuspended.Should().Be(1, "the 14 days start with the notice that reached someone");
    }

    private void AtHostTime()
        => _clock.Advance(
            fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow() - _clock.GetUtcNow());

    // 到期日放遠，只看閒置。
    private async Task<Guid> SeedUnusedAsync(string name, TimeSpan age)
    {
        await HeartbeatAsync();
        return await SeedAsync(name, expiresIn: TimeSpan.FromDays(3000), age: age);
    }

    private Task UsedAsync(Guid keyId, DateTimeOffset at)
        => WithDbAsync(db => db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "ApiKeyUsage" ("KeyId", "LastUsedAt") VALUES ({keyId}, {at.ToUniversalTime()})
            ON CONFLICT ("KeyId") DO UPDATE SET "LastUsedAt" = EXCLUDED."LastUsedAt"
            """));

    // 別的金鑰有使用紀錄、背景工作一小時前也跑過：遙測與排程都正常，測試才能一次跳過好幾天。
    private async Task HeartbeatAsync(TimeSpan? ago = null, TimeSpan? lastRun = null)
    {
        await UsedAsync(Guid.Empty, _clock.GetUtcNow() - (ago ?? TimeSpan.Zero));
        var ranAt = _clock.GetUtcNow() - (lastRun ?? TimeSpan.FromHours(1));
        await WithDbAsync(db => db.Database.ExecuteSqlAsync(
            $"""UPDATE "KeyNoticeScanState" SET "LastRunAt" = {ranAt.ToUniversalTime()}"""));
    }

    private async Task<DateTimeOffset?> LastOutageAsync()
    {
        DateTimeOffset? last = null;
        await WithDbAsync(async db => last = (await db.KeyNoticeScanStates.AsNoTracking().SingleOrDefaultAsync())
            ?.LastOutageAt);

        return last;
    }

    private async Task<KeyNoticeScanResponse> ScanAsync(INotificationSender? channel = null)
    {
        // 每一輪都是新的 scope 與 handler：去重只能靠資料庫，等同跨副本與重啟。
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var handler = ActivatorUtilities.CreateInstance<KeyNoticeScanHandler>(
            scope.ServiceProvider, _clock, new FixedSettings(_settings),
            channel ?? Sender);

        var result = await handler.HandleAsync();

        result.IsSuccess.Should().BeTrue();
        return result.Value;
    }

    private async Task<Guid> SeedAsync(
        string name, TimeSpan expiresIn, string? tenant = null, TimeSpan? age = null)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (key, _) = ApiKey.Create(
            "consumer-a", tenant ?? _tenant, name, "Production", ["seed:read"], _clock.GetUtcNow() + expiresIn,
            Guid.NewGuid(), scope.ServiceProvider.GetRequiredService<IApiKeyHasher>());
        key.ClearDomainEvents();
        db.ApiKeys.Add(key);
        db.Entry(key).Property(k => k.CreatedAt).CurrentValue = _clock.GetUtcNow() - (age ?? TimeSpan.Zero);
        await db.SaveChangesAsync();

        return key.Id;
    }

    private Task SetAsync<TValue>(
        Guid keyId, System.Linq.Expressions.Expression<Func<ApiKey, TValue>> property, TValue value)
        => WithDbAsync(async db =>
        {
            var key = await db.ApiKeys.SingleAsync(k => k.Id == keyId);
            db.Entry(key).Property(property).CurrentValue = value;
            await db.SaveChangesAsync();
        });

    private async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private sealed class FixedSettings(PlatformSettingsSnapshot settings) : IPlatformSettingsReader
    {
        public Task<PlatformSettingsSnapshot> ReadAsync(CancellationToken cancel = default)
            => Task.FromResult(settings);
    }
}
