using System.Data.Common;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>
/// ADR-038 §6: EF writes one save as a single SQL string, which grows with the number of rows and would
/// reach the large object heap.
/// </summary>
[Collection(MessagingTestGroup.Name)]
public sealed class SaveBatchTests(MessagingFixture fixture)
{
    private const int LargeObjectBytes = 85_000;

    private sealed class CommandSizes : DbCommandInterceptor
    {
        public List<int> Bytes { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Bytes.Add(command.CommandText.Length * sizeof(char));
            return new(result);
        }
    }

    [Fact]
    public async Task SavingManyRows_KeepsEveryCommandOffTheLargeObjectHeap()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var sizes = new CommandSizes();
        // 沿用服務的設定，只多掛一個觀察者。
        var options = new DbContextOptionsBuilder<AppDbContext>(
                scope.ServiceProvider.GetRequiredService<DbContextOptions<AppDbContext>>())
            .AddInterceptors(sizes)
            .Options;
        await using var db = new AppDbContext(options);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var now = DateTimeOffset.UtcNow;
        var rule = new SecurityAlertRule("SAVE_BATCH_TEST", true, 1, 10);
        var alerts = Enumerable.Range(0, 500)
            .Select(i => SecurityEventAlert.Raise(rule, Activity($"target-{i}", 1), now, now))
            .ToList();

        db.SecurityEventAlerts.AddRange(alerts);
        await db.SaveChangesAsync();
        foreach (var alert in alerts)
            alert.Absorb(Activity(alert.Target, 2), now.AddMinutes(1));
        await db.SaveChangesAsync();

        (await db.SecurityEventAlerts.CountAsync(a => a.Type == rule.Type && a.Count > 1)).Should().Be(500);
        sizes.Bytes.Should().HaveCountGreaterThan(2)
            .And.OnlyContain(bytes => bytes < LargeObjectBytes);

        TargetActivity Activity(string target, long settled) => new(target, settled, 0, settled, now, now, "tenant-a");
    }
}
