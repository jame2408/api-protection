using ApiKeyManagement.Infrastructure.Telemetry;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.FunctionalTests.Messaging;

[Collection(MessagingTestGroup.Name)]
public class UsageMetricsStoreTests(MessagingFixture fixture)
{
    [Fact]
    public async Task Append_WithAnAttemptMissingItsSourceIp_KeepsTheWholeBatch()
    {
        var keyId = Guid.NewGuid();
        var now = fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();
        var store = fixture.Factory.Services.GetRequiredService<RedisUsageMetricsStore>();

        await store.AppendAsync(
        [
            new ValidationAttempt(keyId, "tenant-metrics", null!, now, Success: false),
            new ValidationAttempt(keyId, "tenant-metrics", "10.0.0.1", now, Success: true),
        ]);

        var samples = await store.ReadSamplesAsync(keyId, now.AddMinutes(-1), now.AddMinutes(1)).ToListAsync();
        samples.Select(s => s.SourceIp).Should().BeEquivalentTo(string.Empty, "10.0.0.1");
    }

    [Fact]
    public async Task Count_SeparatesFailuresAndHonoursTheWindow()
    {
        var (busy, idle) = (Guid.NewGuid(), Guid.NewGuid());
        await Store.AppendAsync(
        [
            Attempt(busy, TimeSpan.FromMinutes(6), success: false),
            Attempt(busy, TimeSpan.FromMinutes(4), success: false),
            Attempt(busy, TimeSpan.FromMinutes(2), success: true),
            Attempt(busy, TimeSpan.Zero, success: true),
        ]);

        var counts = await Store.CountAsync([busy, idle], Now.AddMinutes(-5), Now);

        counts.Should().BeEquivalentTo([new AttemptCounts(busy, 3, 1), new AttemptCounts(idle, 0, 0)]);
        (await Store.FindTenantIdAsync(busy)).Should().Be("tenant-metrics");
        (await Store.FindTenantIdAsync(idle)).Should().BeNull();
    }

    [Fact]
    public async Task Count_OfAKeyBeyondTheAttemptLimit_KeepsTheFailureRateTrue()
    {
        // 每 10 次失敗 1 次；上限 100 只留得下最後一段。
        const int limit = 100;
        var keyId = Guid.NewGuid();
        var store = ActivatorUtilities.CreateInstance<RedisUsageMetricsStore>(
            fixture.Factory.Services, Options.Create(new TelemetryOptions { MaxAttemptsPerKey = limit }));
        await store.AppendAsync([.. Enumerable.Range(0, 5 * limit)
            .Select(i => Attempt(keyId, TimeSpan.FromSeconds((5 * limit) - i), success: i % 10 != 0))]);

        var counts = await store.CountAsync([keyId], Now.AddHours(-1), Now);

        counts.Should().Equal(new AttemptCounts(keyId, limit, limit / 10));
    }

    [Fact]
    public async Task ReadingInPages_CopesWithMoreAttemptsInOneMillisecondThanAPageHolds()
    {
        const int count = 1100;
        var keyId = Guid.NewGuid();
        await Store.AppendAsync([.. Enumerable.Range(0, count).Select(_ => Attempt(keyId, TimeSpan.Zero, success: true))]);
        await Store.AppendAsync([Attempt(keyId, TimeSpan.FromSeconds(1), success: false)]);

        var samples = await Store.ReadSamplesAsync(keyId, Now.AddMinutes(-1), Now).ToListAsync();

        samples.Should().HaveCount(count + 1);
        samples[0].Success.Should().BeFalse();
    }

    [Theory]
    [InlineData(500)]
    [InlineData(1201)]
    public async Task ReadingInPages_ReturnsEverythingInOrder(int count)
    {
        var keyId = Guid.NewGuid();
        Guid[] others = [.. Enumerable.Range(0, count).Select(_ => Guid.NewGuid())];
        await Store.AppendAsync([.. Enumerable.Range(0, count)
            .Select(i => Attempt(keyId, TimeSpan.FromMilliseconds(count - i), success: i % 2 == 0))]);
        await Store.AppendAsync([.. others.Select(other => Attempt(other, TimeSpan.Zero, success: true))]);

        var samples = await Store.ReadSamplesAsync(keyId, Now.AddMinutes(-1), Now).ToListAsync();
        var active = await Store.ReadActiveKeyIdsAsync(Now.AddMinutes(-1)).ToListAsync();

        samples.Should().HaveCount(count).And.BeInAscendingOrder(s => s.Timestamp);
        active.Should().Contain(others).And.Contain(keyId);
    }

    [Theory]
    [InlineData(10, 1)]
    [InlineData(60, 2)]
    [InlineData(null, 2)]
    public async Task Append_ForgetsAttemptsPastTheGivenRetention(int? keepForMinutes, int expected)
    {
        var keyId = Guid.NewGuid();
        await Store.AppendAsync([Attempt(keyId, TimeSpan.FromMinutes(30), success: false)]);

        await Store.AppendAsync(
            [Attempt(keyId, TimeSpan.Zero, success: false)],
            keepForMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null);

        (await Store.CountAsync([keyId], Now.AddHours(-1), Now))
            .Should().Equal(new AttemptCounts(keyId, expected, expected));
    }

    private RedisUsageMetricsStore Store => fixture.Factory.Services.GetRequiredService<RedisUsageMetricsStore>();

    private DateTimeOffset Now => fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();

    private ValidationAttempt Attempt(Guid keyId, TimeSpan age, bool success)
        => new(keyId, "tenant-metrics", "10.0.0.1", Now - age, success);
}
