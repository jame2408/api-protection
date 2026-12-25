using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.CalculateUsageBaselines;
using ApiKeyManagement.Monitoring.Domain;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Hourly calculation over the per-minute counts (no scenario covers it).</summary>
[Collection(MessagingTestGroup.Name)]
public class UsageBaselineCalculationTests(MessagingFixture fixture)
{
    private const int MinutesPerWeek = 7 * 24 * 60;

    [Fact]
    public async Task Calculate_AfterTheObservationPeriod_UsesTheLastSevenDays()
    {
        var now = fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();
        var until = UsageMinuteBucket.MinuteOf(now);
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var observed = UsageBaseline.Start(Guid.NewGuid(), "tenant-A", now.AddDays(-7).ToUniversalTime());
        var young = UsageBaseline.Start(Guid.NewGuid(), "tenant-A", now.AddDays(-6).ToUniversalTime());
        db.UsageBaselines.AddRange(observed, young);
        // 每分鐘 120 次共一週，外加一筆超過保留期的舊資料。
        db.UsageMinuteBuckets.AddRange(Enumerable.Range(1, MinutesPerWeek)
            .Select(i => new UsageMinuteBucket(observed.Id, until.AddMinutes(-i), 120)));
        db.UsageMinuteBuckets.Add(new UsageMinuteBucket(observed.Id, until.AddDays(-8), 999_999));
        await db.SaveChangesAsync();

        var result = await scope.ServiceProvider.GetRequiredService<ICalculateUsageBaselinesHandler>()
            .HandleAsync();

        result.IsSuccess.Should().BeTrue();
        var stored = await db.UsageBaselines.AsNoTracking().SingleAsync(b => b.Id == observed.Id);
        stored.Status.Should().Be(BaselineStatus.Active);
        stored.AvgRequestRate.Should().Be(2);
        stored.P95RequestRate.Should().Be(2);
        stored.LastCalculatedAt.Should().Be(now);
        var pending = await db.UsageBaselines.AsNoTracking().SingleAsync(b => b.Id == young.Id);
        pending.Status.Should().Be(BaselineStatus.Observing);
        pending.P95RequestRate.Should().BeNull();
        (await db.UsageMinuteBuckets.CountAsync(b => b.KeyId == observed.Id)).Should().Be(MinutesPerWeek);
    }
}
