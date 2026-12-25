using System.Diagnostics.Metrics;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.BackgroundJobs;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using AwesomeAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>The gauges that tell an operator events are stuck or were given up.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class OutboxStatisticsTests(MessagingFixture fixture) : IAsyncLifetime
{
    private const string OldestAge = "apikeymgmt.outbox.oldest_unsent_age";
    private const string Abandoned = "apikeymgmt.outbox.abandoned";

    public Task InitializeAsync() => ClearAsync();

    public Task DisposeAsync() => ClearAsync();

    [Fact]
    public async Task Refresh_MeasuresTheOldestEventStillOwed_AndCountsTheAbandonedApart()
    {
        await using var host = fixture.Factory.WithWebHostBuilder(_ => { });
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().ToUniversalTime();
        var delivered = Message(now.AddDays(-2), processedAt: now);
        var abandoned = Message(now.AddDays(-9), processedAt: null);
        abandoned.DeadLetteredAt = now.AddDays(-8);
        abandoned.LastError = OutboxRelay.AbandonedPrefix + "broker refused";
        var deadLettered = Message(now.AddMinutes(-20), processedAt: null);
        deadLettered.DeadLetteredAt = now.AddMinutes(-19);
        deadLettered.LastError = "broker refused";
        db.OutboxMessages.AddRange(delivered, abandoned, deadLettered, Message(now.AddMinutes(-5), null));
        await db.SaveChangesAsync();

        var statistics = scope.ServiceProvider.GetRequiredService<OutboxStatistics>();
        await statistics.RefreshAsync(db);

        Read(host.Services).Should().BeEquivalentTo(
            new Dictionary<string, double> { [OldestAge] = 1200, [Abandoned] = 1 });

        await db.OutboxMessages.Where(m => m.ProcessedAt == null && m.LastError != abandoned.LastError)
            .ExecuteDeleteAsync();
        await statistics.RefreshAsync(db);

        Read(host.Services)[OldestAge].Should().Be(0, "nothing is owed any more");
    }

    [Fact]
    public async Task RelayJob_RefreshesTheFigures_WhileTheBrokerIsUnavailable()
    {
        await using var host = fixture.Factory.WithWebHostBuilder(_ => { });
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().ToUniversalTime();
        db.OutboxMessages.Add(Message(now.AddMinutes(-7), processedAt: null));
        await db.SaveChangesAsync();
        // 從未啟動的 bus 一直是不健康的。
        var bus = Bus.Factory.CreateUsingRabbitMq(cfg => cfg.Host(fixture.RabbitMqUri));
        using var job = new OutboxRelayBackgroundService(
            host.Services.GetRequiredService<IServiceScopeFactory>(), bus,
            Options.Create(new BackgroundJobOptions { OutboxRelayInterval = TimeSpan.FromMilliseconds(20) }),
            NullLogger<OutboxRelayBackgroundService>.Instance);

        await job.StartAsync(CancellationToken.None);
        await Eventually.UntilAsync(
            () => Task.FromResult(Read(host.Services)[OldestAge] == 420),
            "the age of the waiting event is measured", TimeSpan.FromSeconds(15));
        await job.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task TheQuery_CanBeAnsweredFromTheIndexOfUndeliveredRows()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        // 測試表很小，規劃器一定選循序掃描；這裡要問的是索引能不能用。
        await db.Database.ExecuteSqlRawAsync("SET LOCAL enable_seqscan = off");
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "EXPLAIN " + OutboxStatistics.Query.Replace("{0}", "'[abandoned] '");

        var plan = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                plan.Add(reader.GetString(0));
        }

        string.Join('\n', plan).Should().Contain("IX_OutboxMessages_Unsent");
    }

    private static Dictionary<string, double> Read(IServiceProvider services)
    {
        var meters = services.GetRequiredService<IMeterFactory>();
        services.GetRequiredService<OutboxStatistics>();
        var values = new Dictionary<string, double>();
        using var listener = new MeterListener
        {
            // 只聽這個 host 的 meter，其他測試的 host 不算。
            InstrumentPublished = (instrument, self) =>
            {
                if (instrument.Meter.Name == OutboxStatistics.MeterName && instrument.Meter.Scope == meters)
                    self.EnableMeasurementEvents(instrument);
            },
        };
        listener.SetMeasurementEventCallback<double>((instrument, value, _, _) => values[instrument.Name] = value);
        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) => values[instrument.Name] = value);
        listener.Start();
        listener.RecordObservableInstruments();

        return values;
    }

    private async Task ClearAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages.ExecuteDeleteAsync();
    }

    private static OutboxMessage Message(DateTimeOffset createdAt, DateTimeOffset? processedAt) => new()
    {
        EventId = Guid.NewGuid(),
        EventType = "StatisticsProbe",
        AggregateId = "probe",
        OccurredAt = createdAt,
        Payload = "{}",
        CreatedAt = createdAt,
        ProcessedAt = processedAt,
    };
}
