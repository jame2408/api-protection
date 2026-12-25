using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.NotifyKeyHolders;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Key holders are told about keys that are about to expire (api-spec.md §3.2.12).</summary>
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
            """DELETE FROM "ApiKeys"; DELETE FROM "ApiKeyUsage"; DELETE FROM "KeyNotices";"""));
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

    private async Task<KeyNoticeScanResponse> ScanAsync()
    {
        // 每一輪都是新的 scope 與 handler：去重只能靠資料庫，等同跨副本與重啟。
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var handler = ActivatorUtilities.CreateInstance<KeyNoticeScanHandler>(
            scope.ServiceProvider, _clock, new FixedSettings(_settings));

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
