using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>PausedPeriods is a list in one jsonb column: changes are detected by its content.</summary>
[Collection(MessagingTestGroup.Name)]
public class UsageBaselineStorageTests(MessagingFixture fixture)
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task PausedPeriodsChangedInPlace_AreStored()
    {
        var keyId = await SeedPausedBaselineAsync();

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var baseline = await db.UsageBaselines.SingleAsync(b => b.Id == keyId);
            // 讀回來的實體持有 List；domain 目前只整個換掉，這裡模擬就地修改。
            ((List<PausedPeriod>)baseline.PausedPeriods).Add(new PausedPeriod(Start.AddHours(1), null));
            await db.SaveChangesAsync();
        }

        using var reading = fixture.Factory.Services.CreateScope();
        var stored = await reading.ServiceProvider.GetRequiredService<AppDbContext>()
            .UsageBaselines.SingleAsync(b => b.Id == keyId);
        stored.PausedPeriods.Should().HaveCount(2);
    }

    [Fact]
    public async Task PausedPeriodsReplacedWithTheSameContent_AreNotRewritten()
    {
        var keyId = await SeedPausedBaselineAsync();
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var baseline = await db.UsageBaselines.SingleAsync(b => b.Id == keyId);

        baseline.ForgetPausesBefore(Start.AddDays(-1));
        db.ChangeTracker.DetectChanges();

        db.Entry(baseline).State.Should().Be(EntityState.Unchanged);
    }

    private async Task<Guid> SeedPausedBaselineAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var baseline = UsageBaseline.Start(Guid.NewGuid(), "tenant-paused", Start);
        baseline.Pause(Start);
        db.UsageBaselines.Add(baseline);
        await db.SaveChangesAsync();
        return baseline.Id;
    }
}
